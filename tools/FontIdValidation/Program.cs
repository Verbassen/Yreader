using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Yreader.App.Fonts;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var root = Path.GetFullPath(args[0]); var mode = args.Length > 1 ? args[1] : "parity";
        var output = Path.Combine(root,"artifacts","qa","fontid-0.1.58");
        var model = Path.Combine(root,"models","fontid");
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(output,"python-results.json")));
        var labels = JsonSerializer.Deserialize<ModelFontIdentity[]>(File.ReadAllText(Path.Combine(model,"labels.json")))!;
        if (mode == "parity")
        {
            var positions = Floats(Path.Combine(model,"positions.f32"));
            using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
            using var session = new InferenceSession(Path.Combine(model,"model.onnx"),options);
            var records = new List<object>();
            foreach (var row in reference.RootElement.GetProperty("samples").EnumerateArray())
            {
                var id=row.GetProperty("id").GetString()!;
                var (sample,group)=Read(row);
                var input=FontIdPreprocessor.Create(sample,group,positions);
                var referenceShape=row.GetProperty("spatialShape").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
                if (input.Rows!=referenceShape[0] || input.Columns!=referenceShape[1]) throw new InvalidDataException("Patch geometry mismatch: "+id);
                var pixelError=MaxError(input.PixelValues,Floats(Path.Combine(output,id+".pixel_values.bin")));
                var positionError=MaxError(input.PositionEmbeddings,Floats(Path.Combine(output,id+".position_embeddings.bin")));
                if (pixelError>.008 || positionError>.00001) throw new InvalidDataException($"Preprocessing mismatch {id}: pixels={pixelError} positions={positionError}");
                using var outputs=session.Run(Inputs(input),["font"]);
                var logits=outputs.Single().AsTensor<float>().ToArray();
                var logitError=MaxError(logits,Floats(Path.Combine(output,id+".font-logits.bin")));
                var top=Enumerable.Range(0,75).OrderByDescending(i=>logits[i]).Take(3).Select(i=>labels[i].ClassName).ToArray();
                var matches=top.SequenceEqual(row.GetProperty("top3").EnumerateArray().Select(x=>x.GetString()));
                if (!matches) throw new InvalidDataException("C# top-three mismatch: "+id);
                records.Add(new {id,pixelError,positionError,logitError,top3=top,sameTop3=matches});
            }
            Write("csharp-parity.json",records);
        }
        else if (mode == "flow")
        {
            using var process=Process.GetCurrentProcess();
            object Memory(){process.Refresh();return new {privateBytes=process.PrivateMemorySize64,workingSet=process.WorkingSet64,peakWorkingSet=process.PeakWorkingSet64};}
            ReaderFontCatalog.Configure(Path.Combine(output,"flow-data"));
            var fonts=ReaderFontCatalog.Current.GetChoicesAsync().GetAwaiter().GetResult();
            var installed=fonts.Count(f=>f.Available);
            var before=Memory();
            using var classifier=new FontIdClassifier(model);
            var provider=new FontCandidateProvider(classifier);
            var records=new List<object>();
            foreach(var row in reference.RootElement.GetProperty("samples").EnumerateArray())
            {
                var (sample,group)=Read(row);var watch=Stopwatch.StartNew();
                var prediction=classifier.ClassifyAsync(sample,group,CancellationToken.None).GetAwaiter().GetResult();
                var classificationMs=watch.Elapsed.TotalMilliseconds;
                var coldMemory=Memory();
                watch.Restart();
                var result=provider.AnalyzeAsync(sample,group,fonts,null,"SimSun",18,1,CancellationToken.None).GetAwaiter().GetResult();
                var card=new FontMatchWindow();card.SetGroups([group],group);card.SetCandidates(result.Candidates,fonts,null,result.Model?.ModelName);
                var selected=result.Candidates[0];
                card.ShowPreview(sample,group,selected.Font.Available?ReaderFontCatalog.Current.Resolve(selected.Font):null,selected.Size,1);
                card.SetReady(result.Notice!,selected.Font.Available||selected.Font.CanDownload,selected.Font.CanDownload);
                var body=(FrameworkElement)card.Content;
                body.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/Yreader;component/Themes/Colors.xaml",UriKind.Relative)});
                body.Measure(new Size(380,double.PositiveInfinity));body.Arrange(new Rect(0,0,380,body.DesiredSize.Height));body.UpdateLayout();
                var fullMs=watch.Elapsed.TotalMilliseconds;
                if(records.Count==0 || row.GetProperty("id").GetString()=="Microsoft YaHei-36-6")
                {
                    var bitmap=new RenderTargetBitmap(380,(int)Math.Ceiling(body.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(body);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(output,row.GetProperty("id").GetString()+".card.png"));encoder.Save(file);
                }
                records.Add(new {id=row.GetProperty("id").GetString(),prediction.LoadMs,prediction.InferenceMs,classificationMs,coldMemory,fullKnownTextToOffscreenPreviewMs=fullMs,
                    candidates=result.Candidates.Select(c=>new {c.Font.Name,c.Font.Family,c.Font.Available,c.Font.CanDownload,c.VisualReview,model=c.ModelPrediction is not null})});
                card.Close();
            }
            Write("csharp-flow.json",new {before,after=Memory(),installedFonts=installed,downloadCatalog=ReaderFontCatalog.Downloads.Count,environment=new {cpu=Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),cores=Environment.ProcessorCount},records});
        }
        else if(mode=="download")
        {
            var dataRoot=Path.Combine(output,"download-smoke-data");ReaderFontCatalog.Configure(dataRoot);
            var catalog=ReaderFontCatalog.Current;
            var records=new List<object>();
            foreach(var family in new[]{"Geostar","Noto Sans SC","Noto Serif SC","ABeeZee"})
            {
                var definition=ReaderFontCatalog.Downloads.Single(d=>d.Family==family);
                var font=new ReaderFont(definition.Id,definition.Name,definition.Family,false,definition.Id);
                var watch=Stopwatch.StartNew();
                var loaded=catalog.DownloadAsync(font,new Progress<double>(),CancellationToken.None).GetAwaiter().GetResult();
                var resolved=catalog.Resolve(loaded);
                var text=family.StartsWith("Noto",StringComparison.Ordinal)?"中文正文测试":"Example";
                var covers=ReaderFontCatalog.Covers(resolved,text);
                if(!loaded.Available || !covers) throw new InvalidDataException("Downloaded font preview cannot cover known sample: "+family);
                records.Add(new {family,ms=watch.Elapsed.TotalMilliseconds,fontUri=definition.FontUri.ToString(),privateDataRoot=dataRoot,loaded.Available,covers});
            }
            Write("download-smoke.json",records);
        }
        Console.WriteLine("FontID "+mode+" passed.");
        void Write(string name,object value)=>File.WriteAllText(Path.Combine(output,name),JsonSerializer.Serialize(value,new JsonSerializerOptions {WriteIndented=true}));
    }

    private static NamedOnnxValue[] Inputs(FontIdInput input)=>
    [NamedOnnxValue.CreateFromTensor("pixel_values",new DenseTensor<float>(input.PixelValues,[1,256,768])),
     NamedOnnxValue.CreateFromTensor("pixel_attention_mask",new DenseTensor<long>(input.AttentionMask,[1,256])),
     NamedOnnxValue.CreateFromTensor("position_embeddings",new DenseTensor<float>(input.PositionEmbeddings,[1,256,768]))];
    private static (FontSample,FontTextGroup) Read(JsonElement row)
    {
        var bitmap=new BitmapImage(new Uri(row.GetProperty("image").GetString()!));
        var image=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);image.Freeze();
        var pixels=new byte[image.PixelWidth*image.PixelHeight*4];image.CopyPixels(pixels,image.PixelWidth*4,0);
        var sample=new FontSample{Image=image,Pixels=pixels,Width=image.PixelWidth,Height=image.PixelHeight,ScreenBounds=new(0,0,image.PixelWidth,image.PixelHeight),Pointer=new(15,15)};
        var text=row.GetProperty("text").GetString()!;
        return(sample,new(text,new(0,0,sample.Width,sample.Height),[new(text,new(0,0,sample.Width,sample.Height))]));
    }
    private static float MaxError(float[] a,float[] b)=>a.Zip(b,(x,y)=>Math.Abs(x-y)).Max();
    private static float[] Floats(string path){var bytes=File.ReadAllBytes(path);var values=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,values,0,bytes.Length);return values;}
}
