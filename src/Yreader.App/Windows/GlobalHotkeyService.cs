using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.App.Windows;

public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private const int WmHotkey = 0x0312;
    private readonly IntPtr _handle;
    private readonly HwndSource _source;
    private readonly Dictionary<HotkeyAction, Registration> _registrations = [];
    private readonly Dictionary<int, HotkeyAction> _actionsById = [];
    private int _nextId = 0x2100;
    private bool _disposed;

    public GlobalHotkeyService(Window window)
    {
        _handle = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_handle) ?? throw new InvalidOperationException("无法连接窗口消息循环。");
        _source.AddHook(WndProc);
    }

    public event EventHandler<HotkeyAction>? Triggered;

    public bool IsRegistered(HotkeyAction action) => _registrations.ContainsKey(action);

    public bool TryRegister(HotkeyBinding binding, out string? error)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_registrations.TryGetValue(binding.Action, out var current) && current.Binding == binding)
        {
            error = null;
            return true;
        }

        var candidateId = _nextId++;
        var modifiers = (uint)(binding.Modifiers | HotkeyModifiers.NoRepeat);
        if (!RegisterHotKey(_handle, candidateId, modifiers, binding.VirtualKey))
        {
            error = $"快捷键已被系统或其他程序占用（错误码 {Marshal.GetLastWin32Error()}）。";
            return false;
        }

        if (current is not null)
        {
            UnregisterHotKey(_handle, current.Id);
            _actionsById.Remove(current.Id);
        }

        _registrations[binding.Action] = new Registration(candidateId, binding);
        _actionsById[candidateId] = binding.Action;
        error = null;
        return true;
    }

    public bool TryApplyAll(IReadOnlyList<HotkeyBinding> bindings, out string? error)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pending = new List<(HotkeyAction Action, Registration Registration)>();
        foreach (var binding in bindings)
        {
            if (_registrations.TryGetValue(binding.Action, out var current) && current.Binding == binding)
            {
                continue;
            }

            var candidateId = _nextId++;
            var modifiers = (uint)(binding.Modifiers | HotkeyModifiers.NoRepeat);
            if (!RegisterHotKey(_handle, candidateId, modifiers, binding.VirtualKey))
            {
                var win32Error = Marshal.GetLastWin32Error();
                foreach (var item in pending)
                {
                    UnregisterHotKey(_handle, item.Registration.Id);
                }

                error = $"{GetActionName(binding.Action)}快捷键已被占用（错误码 {win32Error}）。原快捷键保持不变。";
                return false;
            }

            pending.Add((binding.Action, new Registration(candidateId, binding)));
        }

        foreach (var item in pending)
        {
            if (_registrations.TryGetValue(item.Action, out var current))
            {
                UnregisterHotKey(_handle, current.Id);
                _actionsById.Remove(current.Id);
            }

            _registrations[item.Action] = item.Registration;
            _actionsById[item.Registration.Id] = item.Action;
        }

        error = null;
        return true;
    }

    public void Unregister(HotkeyAction action)
    {
        if (!_registrations.Remove(action, out var registration))
        {
            return;
        }

        UnregisterHotKey(_handle, registration.Id);
        _actionsById.Remove(registration.Id);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var registration in _registrations.Values)
        {
            UnregisterHotKey(_handle, registration.Id);
        }

        _registrations.Clear();
        _actionsById.Clear();
        _source.RemoveHook(WndProc);
        _disposed = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && _actionsById.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            if (action == HotkeyAction.MatchFont)
                _source.Dispatcher.BeginInvoke(() => { if (!_disposed) Triggered?.Invoke(this, action); }, System.Windows.Threading.DispatcherPriority.Input);
            else Triggered?.Invoke(this, action);
        }

        return IntPtr.Zero;
    }

    private static string GetActionName(HotkeyAction action) => action switch
    {
        HotkeyAction.Boss => "Boss ",
        HotkeyAction.ToggleClickThrough => "点击穿透",
        HotkeyAction.MatchFont => "字体匹配",
        _ => string.Empty
    };

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    private sealed record Registration(int Id, HotkeyBinding Binding);
}
