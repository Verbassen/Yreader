using System.Windows.Media;
using Yreader.App.Fonts;

namespace Yreader.Tests;

[Collection("Font matching desktop")]
public sealed class FontIdTests
{
    [Theory]
    [InlineData(70,400,112,576)]
    [InlineData(1,4000,16,4096)]
    [InlineData(4000,1,4096,16)]
    [InlineData(320,320,256,256)]
    public void Patch_geometry_matches_official_aspect_ratio_search(int height,int width,int targetHeight,int targetWidth)
    {
        var actual=FontIdPreprocessor.TargetSize(height,width);
        Assert.Equal((targetHeight,targetWidth),actual);
        Assert.True(actual.Height/16*(actual.Width/16)<=256);
    }

    [Fact]
    public void Open_download_catalog_is_pinned_distinct_and_preserves_model_identity()
    {
        var catalog=ReaderFontCatalog.Downloads;
        Assert.Equal(1484,catalog.Count);
        Assert.Equal(catalog.Count,catalog.Select(font=>font.Id).Distinct().Count());
        var open=catalog.Where(font=>font.Id.StartsWith("google-",StringComparison.Ordinal)).ToArray();
        Assert.Equal(1482,open.Length);
        Assert.All(open,font=>
        {
            Assert.Equal("raw.githubusercontent.com",font.FontUri.Host);
            Assert.Equal("https",font.FontUri.Scheme);
            Assert.Contains("/google/fonts/1d0e46c7933245c8180fe83e47917961c913bbdb/ofl/",font.FontUri.AbsoluteUri);
            Assert.EndsWith("/OFL.txt",font.LicenseUri.AbsoluteUri);
        });
        var noto=open.Single(font=>font.Family=="Noto Sans SC");
        var identity=new ModelFontIdentity("NotoSansSC","","Noto Sans SC","family","FontID");
        var candidate=FontCandidateProvider.MapIdentity(identity,[new(noto.Id,noto.Name,noto.Family,false,noto.Id)]);
        Assert.Equal("NotoSansSC",candidate.Name);Assert.False(candidate.Available);Assert.True(candidate.CanDownload);
        Assert.Equal(noto.Id,candidate.AssetId);
        var missing=FontCandidateProvider.MapIdentity(identity with {ClassName="Unknown FontID font",Family="Unknown FontID font"},[]);
        Assert.False(missing.CanDownload);Assert.Equal("Unknown FontID font",missing.Name);
    }

    [Fact]
    public void Fontid_predictions_are_separate_from_local_alternatives_and_stay_unconfirmed()=>Sta(()=>
    {
        var (sample,group)=FontModelTests.Fixture();
        var classifier=new FontModelTests.FixtureClassifier((_,_,_)=>Task.FromResult(FontModelTests.Prediction("Arial") with {ModelName="FontID"}));
        var result=new FontCandidateProvider(classifier).AnalyzeAsync(sample,group,FontModelTests.Fonts,null,"SimSun",18,1,CancellationToken.None).GetAwaiter().GetResult();
        Assert.NotNull(result.Candidates[0].ModelPrediction);
        Assert.Contains(result.Candidates,candidate=>candidate.ModelPrediction is null);
        Assert.Contains("尚未确认",result.Notice!);
        Assert.All(result.Candidates.Where(candidate=>candidate.ModelPrediction is not null),candidate=>Assert.Contains("model:",candidate.Font.Id));
        Assert.Equal(1,classifier.Calls);
    });

    [Fact]
    public void Actual_fontid_cpu_session_reuses_weights_and_validates_resource_integrity()=>Sta(()=>
    {
        var (sample,group)=FontModelTests.Fixture();
        using var classifier=new FontIdClassifier(Path.Combine(AppContext.BaseDirectory,"Models","fontid"));
        var first=classifier.ClassifyAsync(sample,group,CancellationToken.None).GetAwaiter().GetResult();
        var second=classifier.ClassifyAsync(sample,group,CancellationToken.None).GetAwaiter().GetResult();
        Assert.Equal("FontID",first.ModelName);Assert.True(first.LoadMs>0);Assert.Equal(0,second.LoadMs);
        Assert.Equal(2,classifier.InferenceCount);
        Assert.Equal(first.Predictions.Select(p=>p.Identity.ClassName),second.Predictions.Select(p=>p.Identity.ClassName));
        Assert.Equal(3,first.Predictions.Count);
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(()=>classifier.ClassifyAsync(sample,group,cancel.Token).GetAwaiter().GetResult());
        Assert.Equal(2,classifier.InferenceCount);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_or_damaged_fontid_falls_back_without_losing_local_choices(bool damaged)=>Sta(()=>
    {
        var path=Path.Combine(Path.GetTempPath(),"fontid-broken-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(path);
        if(damaged) File.WriteAllText(Path.Combine(path,"model.onnx"),"damaged");
        using var classifier=new FontIdClassifier(path);
        var (sample,group)=FontModelTests.Fixture();
        var result=new FontCandidateProvider(classifier).AnalyzeAsync(sample,group,FontModelTests.Fonts,null,"Arial",18,1,CancellationToken.None).GetAwaiter().GetResult();
        Assert.Null(result.Model);Assert.Contains("回退",result.Notice!);Assert.NotEmpty(result.Candidates);
    });

    private static void Sta(Action action)
    {
        Exception? failure=null;var thread=new Thread(()=>{try{action();}catch(Exception e){failure=e;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
