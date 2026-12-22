using Yreader.Core.Services;

namespace Yreader.App.ViewModels;

public partial class WorkspaceViewModel
{
    public ReadingFontStyle ReadingFontStyle => new(Settings.Appearance.FontFamily, Settings.Appearance.FontAssetId,
        Settings.Appearance.FontSize, Settings.Appearance.FontWeight);
    public ReadingMatchStyle ReadingMatchStyle => new(ReadingFontStyle, Settings.Appearance.LineHeight, Settings.Appearance.CharacterSpacing);

    public Task<bool> ApplyMatchedFontAsync(ReadingFontStyle style, CancellationToken cancellationToken = default) =>
        ApplyMatchedStyleAsync(new(style, Settings.Appearance.LineHeight), ReadingMatchFields.Font | ReadingMatchFields.Size, cancellationToken);

    public async Task<bool> ApplyMatchedStyleAsync(ReadingMatchStyle chosen, ReadingMatchFields fields, CancellationToken cancellationToken = default)
    {
        if (fields == ReadingMatchFields.None || (fields & ~ReadingMatchFields.All) != 0) return false;
        await _settingsApplyGate.WaitAsync(cancellationToken);
        var previous = ReadingMatchStyle;
        var style = previous.SelectFrom(chosen, fields);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!FontMatchPolicy.IsSupportedSize(style.Font.Size) || string.IsNullOrWhiteSpace(style.Font.Family)
                || style.Font.Weight is < 100 or > 900 || !LineSpacingPolicy.IsSupported(style.LineHeight)
                || !CharacterSpacingPolicy.IsSupported(style.CharacterSpacing)) return false;
            SetMatchedFields(style, fields);
            ApplyReaderAppearance?.Invoke();
            // Commit only a small settings file. No parsing, chapter mutation or full-text indexing.
            await SaveSettingsCoreAsync(cancellationToken);
            OnPropertyChanged(nameof(Settings));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException or InvalidOperationException)
        {
            var current = ReadingMatchStyle;
            var rollback = ReadingMatchFields.None;
            if (current.Font.Family == style.Font.Family && current.Font.AssetId == style.Font.AssetId) rollback |= fields & ReadingMatchFields.Font;
            if (current.Font.Size == style.Font.Size) rollback |= fields & ReadingMatchFields.Size;
            if (current.CharacterSpacing == style.CharacterSpacing) rollback |= fields & ReadingMatchFields.CharacterSpacing;
            if (current.LineHeight == style.LineHeight) rollback |= fields & ReadingMatchFields.LineHeight;
            if (current.Font.Weight == style.Font.Weight) rollback |= fields & ReadingMatchFields.Weight;
            SetMatchedFields(previous, rollback);
            ApplyReaderAppearance?.Invoke();
            OnPropertyChanged(nameof(Settings));
            if (e is OperationCanceledException) throw;
            ReportSettingsProblem("匹配应用或保存失败，已恢复本次修改的阅读样式。" + e.Message);
            return false;
        }
        finally { _settingsApplyGate.Release(); }
    }

    private void SetMatchedFields(ReadingMatchStyle style, ReadingMatchFields fields)
    {
        if ((fields & ReadingMatchFields.Font) != 0)
        {
            Settings.Appearance.FontFamily = style.Font.Family;
            Settings.Appearance.FontAssetId = style.Font.AssetId;
        }
        if ((fields & ReadingMatchFields.Size) != 0) Settings.Appearance.FontSize = style.Font.Size;
        if ((fields & ReadingMatchFields.Weight) != 0) Settings.Appearance.FontWeight = style.Font.Weight;
        if ((fields & ReadingMatchFields.CharacterSpacing) != 0) Settings.Appearance.CharacterSpacing = style.CharacterSpacing;
        if ((fields & ReadingMatchFields.LineHeight) != 0) Settings.Appearance.LineHeight = style.LineHeight;
    }
}
