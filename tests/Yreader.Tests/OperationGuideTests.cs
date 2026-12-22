using System.Text.Json;
using Yreader.App.Windows;
using Yreader.Core.Models;

namespace Yreader.Tests;

public sealed class OperationGuideTests
{
    [Fact]
    public void Guide_uses_current_custom_shortcuts_instead_of_hardcoded_defaults()
    {
        var settings = new AppSettings();
        settings.Shortcuts.TransparentTextMode = "Alt + Q";
        settings.Shortcuts.AddBookmark = "Ctrl + O";
        settings.Shortcuts.FullScreen = "F9";
        settings.Hotkeys = [new(HotkeyAction.Boss, HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x48),
            new(HotkeyAction.ToggleClickThrough, HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x4A)];
        var guide = OperationGuide.Build(settings);
        Assert.Contains("Alt + Q", guide);
        Assert.Contains("Ctrl + O", guide);
        Assert.Contains("F9", guide);
        Assert.Contains(OperationGuide.ClickThroughKey(settings), guide);
        Assert.Contains(OperationGuide.BossKey(settings), guide);
        Assert.DoesNotContain("Ctrl + B", guide);
        Assert.DoesNotContain("F11", guide);
    }

    [Fact]
    public void Transparent_explanation_covers_exit_drag_resize_and_recovery()
    {
        var text = OperationGuide.TransparentMode(new AppSettings());
        foreach (var essential in new[] { "进入与退出", "0.28", "选择文字", "按住 Ctrl", "四角", "松开 Ctrl", "恢复正常阅读", "不是点击穿透" })
            Assert.Contains(essential, text);
    }

    [Theory]
    [InlineData("Left", "左")]
    [InlineData("Right", "右")]
    [InlineData("Top", "上")]
    [InlineData("Bottom", "下")]
    public void Edge_recovery_explains_current_screen_edge(string edge, string label)
    {
        var settings = new AppSettings();
        settings.EdgeHide.Edge = edge;
        Assert.Contains($"屏幕{label}边缘", OperationGuide.EdgeHide(settings));
        Assert.Contains("不是原窗口边缘", OperationGuide.EdgeHide(settings));
    }

    [Fact]
    public void Guide_is_split_into_findable_sections()
    {
        var sections = OperationGuide.Sections(new AppSettings());
        Assert.Equal(new[] { "阅读与定位", "纯文字透明模式", "隐藏与安全恢复", "字体匹配", "设置与快捷键" }, sections.Select(section => section.Title));
        Assert.All(sections, section => Assert.False(string.IsNullOrWhiteSpace(section.Text)));
        Assert.Contains("Ctrl + F", sections.Single(section => section.Title == "字体匹配").Text);
        Assert.Contains("书架外观", sections[0].Text);
    }

    [Fact]
    public void Guide_emphasizes_actions_and_complete_current_key_combinations()
    {
        var settings = new AppSettings();
        settings.Shortcuts.PreviousPageAlternate = "Ctrl + J";
        settings.Shortcuts.TransparentTextMode = "Alt + Q";
        var sections = OperationGuide.Sections(settings);
        Assert.All(sections, section => Assert.Equal(section.Text, string.Concat(section.Spans.Select(span => span.Text))));
        var bold = sections.SelectMany(section => section.Spans).Where(span => span.Emphasized).Select(span => span.Text).ToArray();
        foreach (var action in new[] { "导入", "上一页", "安全找回", "恢复正常阅读", "恢复默认快捷键设置", "Ctrl + J", "Alt + Q", "Tab", "Esc" })
            Assert.Contains(action, bold);
        Assert.DoesNotContain("Ctrl + B", bold);
        settings.Shortcuts.TransparentTextMode = "Ctrl + O";
        var refreshed = OperationGuide.Sections(settings).SelectMany(section => section.Spans).Where(span => span.Emphasized).ToArray();
        Assert.Contains(refreshed, span => span.Text == "Ctrl + O");
        Assert.DoesNotContain(refreshed, span => span.Text == "Alt + Q");
    }

    [Fact]
    public void Single_letter_binding_does_not_bold_letters_inside_file_types_or_other_keys()
    {
        var settings = new AppSettings();
        settings.Shortcuts.PreviousPage = "T";
        var spans = OperationGuide.Sections(settings).SelectMany(section => section.Spans).ToArray();
        Assert.Single(spans, span => span.Emphasized && span.Text == "T");
        Assert.Contains(spans, span => !span.Emphasized && span.Text.Contains("TXT"));
        Assert.Contains(spans, span => span.Emphasized && span.Text == "Tab");
    }

    [Fact]
    public void Old_settings_enable_first_use_explanations_and_seen_flags_survive_restart()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"Appearance":{"FontSize":22}}""")!;
        Assert.False(old.FirstUse.TransparentModeExplained);
        Assert.Equal(22, old.Appearance.FontSize);
        old.FirstUse.TransparentModeExplained = true;
        old.FirstUse.EdgeHideExplained = true;
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!;
        Assert.True(restored.FirstUse.TransparentModeExplained);
        Assert.True(restored.FirstUse.EdgeHideExplained);
        Assert.False(restored.FirstUse.ClickThroughExplained);
        Assert.False(restored.FirstUse.TrayCloseExplained);
    }
}
