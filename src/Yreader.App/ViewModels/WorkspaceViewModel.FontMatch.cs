using Yreader.Core.Services;

namespace Yreader.App.ViewModels;

public partial class WorkspaceViewModel
{
    public ReadingFontStyle ReadingFontStyle => new(Settings.Appearance.FontFamily, Settings.Appearance.FontAssetId, Settings.Appearance.FontSize);

    public async Task<bool> ApplyMatchedFontAsync(ReadingFontStyle style, CancellationToken cancellationToken = default)
    {
        if (!FontMatchPolicy.IsSupportedSize(style.Size) || string.IsNullOrWhiteSpace(style.Family)) return false;
        await _settingsApplyGate.WaitAsync(cancellationToken);
        var previous = ReadingFontStyle;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Settings.Appearance.FontFamily = style.Family;
            Settings.Appearance.FontAssetId = style.AssetId;
            Settings.Appearance.FontSize = style.Size;
            ApplyReaderAppearance?.Invoke();
            // Commit only a small settings file. No parsing, chapter mutation or full-text indexing.
            await SaveSettingsCoreAsync(cancellationToken);
            OnPropertyChanged(nameof(Settings));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException or InvalidOperationException)
        {
            if (ReadingFontStyle == style)
            {
                Settings.Appearance.FontFamily = previous.Family;
                Settings.Appearance.FontAssetId = previous.AssetId;
                Settings.Appearance.FontSize = previous.Size;
                ApplyReaderAppearance?.Invoke();
                OnPropertyChanged(nameof(Settings));
            }
            if (e is OperationCanceledException) throw;
            ReportSettingsProblem("字体应用或保存失败，已保留原阅读样式。" + e.Message);
            return false;
        }
        finally { _settingsApplyGate.Release(); }
    }
}
