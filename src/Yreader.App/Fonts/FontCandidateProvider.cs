namespace Yreader.App.Fonts;

public sealed record FontCandidateResult(IReadOnlyList<FontMatchCandidate> Candidates, string? Notice, FontModelResult? Model);

/// <summary>Model identity and availability stay independent; local alternatives never replace model names.</summary>
public sealed class FontCandidateProvider(IFontClassifier classifier)
{
    public static FontCandidateProvider Current { get; } = new(FontIdClassifier.Current);

    public async Task<FontCandidateResult> AnalyzeAsync(FontSample sample, FontTextGroup group, IReadOnlyList<ReaderFont> fonts,
        string? reported, string currentFamily, double currentSize, double dpi, CancellationToken token)
    {
        var source = string.IsNullOrWhiteSpace(reported) ? null : reported.Trim();
        FontModelResult? model = null;
        string? notice = null;
        // Source evidence has priority, including a named but uninstalled font.
        if (source is null)
        {
            try { model = await classifier.ClassifyAsync(sample, group, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception)
            { notice = "字体模型暂不可用，已回退到本机相近字体。"; }
        }
        token.ThrowIfCancellationRequested();
        var local = await FontVisualMatcher.MatchAsync(sample, group, fonts, source, currentFamily, dpi, token).ConfigureAwait(false);
        var candidates = local.ToList();
        if (source is not null)
        {
            var font = ReaderFontCatalog.ReportedFont(fonts, source);
            if (!candidates.Any(c => c.Font.Id == font.Id && c.ReportedBySource))
                candidates.Insert(0, await FontVisualMatcher.ReviewModelAsync(sample, group, new(font, currentSize, 0, true), dpi, token).ConfigureAwait(false));
            return new(candidates.Take(3).ToArray(), null, null);
        }
        if (model is not null)
        {
            foreach (var prediction in model.Predictions)
            {
                token.ThrowIfCancellationRequested();
                var font = MapIdentity(prediction.Identity, fonts);
                var candidate = new FontMatchCandidate(font, currentSize, double.NaN, false) { ModelPrediction = prediction };
                candidates.Add(await FontVisualMatcher.ReviewModelAsync(sample, group, candidate, dpi, token).ConfigureAwait(false));
            }
            notice = model.ModelName + " 模型推测尚未确认；本机比较候选另列。库外字体仍可能误判，请先预览。";
            if (model.ModelName == "FontID") candidates = candidates.OrderByDescending(candidate => candidate.ModelPrediction is not null).ToList();
        }
        token.ThrowIfCancellationRequested();
        return new(candidates, notice, model);
    }

    public static ReaderFont MapIdentity(ModelFontIdentity identity, IReadOnlyList<ReaderFont> fonts)
    {
        var local = string.IsNullOrWhiteSpace(identity.Family) ? null
            : fonts.FirstOrDefault(font => ReaderFontCatalog.MatchesName(font.Family, identity.Family)
                || ReaderFontCatalog.MatchesName(font.Name, identity.Family));
        // Keep file/axis/weight identity even when it maps to a common installed family.
        return new("model:" + identity.ClassName, identity.ClassName,
            local?.Family ?? (string.IsNullOrWhiteSpace(identity.Family) ? identity.ClassName : identity.Family),
            local?.Available == true, local?.AssetId);
    }
}
