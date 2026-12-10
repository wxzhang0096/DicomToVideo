using System.Security.Cryptography;
using System.Text.Json;
using DicomToVideo.Core;
using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.Imaging.Codec;
using FellowOakDicom.IO.Buffer;

string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
string fixture=Path.Combine(root,"input");Directory.CreateDirectory(fixture);
string output=Path.Combine(root,"output");Directory.CreateDirectory(output);
var encoder=new VideoConverter(Path.GetFullPath(args[1]));
var records=new List<object>();
string Make(string name, bool mono=false, int width=128, int height=96, int frames=12, DicomTransferSyntax? syntax=null)
{
    var ds=new DicomDataset {
        {DicomTag.SOPClassUID,DicomUID.UltrasoundMultiFrameImageStorage},{DicomTag.SOPInstanceUID,DicomUID.Generate()},
        {DicomTag.Rows,(ushort)height},{DicomTag.Columns,(ushort)width},{DicomTag.SamplesPerPixel,(ushort)(mono?1:3)},
        {DicomTag.BitsAllocated,(ushort)(mono?16:8)},{DicomTag.BitsStored,(ushort)(mono?16:8)},
        {DicomTag.HighBit,(ushort)(mono?15:7)},{DicomTag.PixelRepresentation,(ushort)0},
        {DicomTag.PhotometricInterpretation,mono?"MONOCHROME2":"RGB"},{DicomTag.FrameTime,40.0}
    };
    if(!mono)ds.Add(DicomTag.PlanarConfiguration,(ushort)0);
    else {ds.Add(DicomTag.WindowCenter,32768.0);ds.Add(DicomTag.WindowWidth,65536.0);}
    var pixels=DicomPixelData.Create(ds,true);
    for(int f=0;f<frames;f++) {
        var b=new byte[width*height*(mono?2:3)];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
            int p=y*width+x;
            if(mono){ushort v=(ushort)((x*300+y*70+f*700)%65536);b[p*2]=(byte)v;b[p*2+1]=(byte)(v>>8);}
            else {b[p*3]=(byte)(f*17);b[p*3+1]=(byte)(x*255/width);b[p*3+2]=(byte)(y*255/height);}
        }
        pixels.AddFrame(new MemoryByteBuffer(b));
    }
    if(syntax!=null)ds=new DicomTranscoder(ds.InternalTransferSyntax,syntax).Transcode(ds);
    string pth=Path.Combine(fixture,name+".dcm");new DicomFile(ds).Save(pth);return pth;
}
// Set up codec services before constructing encapsulated fixtures.
_ = DicomSource.ReadTiming(new DicomDataset(),1);
string rgb=Make("Color_demo");_ = new DicomSource(rgb);
string gray=Make("Grayscale_16bit",true), odd=Make("Odd_dimensions",width:127,height:95);
string still=Make("Single_image",frames:1);
string compressed=Make("JPEG2000",syntax:DicomTransferSyntax.JPEG2000Lossless);
string fractional=Make("Fractional_rate");var fractionalFile=DicomFile.Open(fractional,FileReadOption.ReadAll);fractionalFile.Dataset.AddOrUpdate(DicomTag.FrameTime,1000.0/29.97);fractionalFile.Save(fractional);
string missing=Make("Missing_timing");var missingFile=DicomFile.Open(missing,FileReadOption.ReadAll);missingFile.Dataset.Remove(DicomTag.FrameTime);missingFile.Save(missing);
string vector=Make("Constant_vector");var vectorFile=DicomFile.Open(vector,FileReadOption.ReadAll);vectorFile.Dataset.AddOrUpdate(DicomTag.FrameTimeVector,Enumerable.Range(0,12).Select(i=>i==0?0.0:50.0).ToArray());vectorFile.Save(vector);
string variable=Make("Variable_timing");var varFile=DicomFile.Open(variable,FileReadOption.ReadAll);varFile.Dataset.AddOrUpdate(DicomTag.FrameTimeVector,Enumerable.Range(0,12).Select(i=>i==0?0.0:i%2==0?80.0:40.0).ToArray());varFile.Save(variable);
string invalid=Path.Combine(fixture,"invalid.dcm");File.WriteAllText(invalid,"not a DICOM");
File.Copy(rgb,Path.Combine(fixture,"extensionless"),true);
Directory.CreateDirectory(Path.Combine(fixture,"nested"));File.Copy(rgb,Path.Combine(fixture,"nested","Color_demo.dcm"),true);
if(FileDiscovery.Expand([fixture],true).Count()!=FileDiscovery.Expand([fixture],false).Count()+1)throw new Exception("Recursive discovery failed");
if(FileDiscovery.Expand([rgb,rgb],false).Count()!=1)throw new Exception("Duplicate discovery failed");
async Task Convert(string path,string label,ConversionOptions? opts=null)
{
    string hash=ConvertHash(path);var info=DicomSource.ReadInfo(path);var last=0;
    var result=await encoder.ConvertAsync(path,output,opts??new(),new Immediate(p=>{if(p.Frame<=last)throw new Exception("Progress order");last=p.Frame;}),CancellationToken.None);
    if(last!=info.Frames || hash!=ConvertHash(path))throw new Exception("Frame count or original changed");
    records.Add(new{Label=label,result.OutputPath,result.Frames,result.Fps,result.Width,result.Height,OriginalUnchanged=true});
    if(label is "rgb" or "gray" or "odd" or "j2k") {
        var src=new DicomSource(path);using var raw=File.Create(Path.Combine(root,label+".expected.bgra"));
        for(int f=0;f<info.Frames;f++)raw.Write(src.RenderBgra(f));
    }
}
await Convert(rgb,"rgb");await Convert(gray,"gray");await Convert(odd,"odd");await Convert(compressed,"j2k");
await Convert(fractional,"fractional");await Convert(missing,"missing");await Convert(vector,"vector");await Convert(rgb,"manual",new(false,12.5));
await Convert(variable,"variable-manual",new(false,20));
await Convert(Path.Combine(fixture,"nested","Color_demo.dcm"),"duplicate-name");
foreach(var (file,opts) in new[]{(still,new ConversionOptions()),(variable,new ConversionOptions())}) {
    try {await encoder.ConvertAsync(file,output,opts,null,CancellationToken.None);throw new Exception("Expected rejection");}catch(InvalidDataException){}
}
using(var cts=new CancellationTokenSource()) {
    int before=Directory.GetFiles(output).Length;
    try {await encoder.ConvertAsync(rgb,output,new(),new Immediate(p=>{if(p.Frame==3)cts.Cancel();}),cts.Token);throw new Exception("Expected cancel");}catch(OperationCanceledException){}
    if(Directory.GetFiles(output).Length!=before)throw new Exception("Canceled output remains");
}
using(var cts=new CancellationTokenSource()) {cts.Cancel();try {await encoder.ConvertAsync(rgb,output,new(),null,cts.Token);throw new Exception("Expected pre-cancel");}catch(OperationCanceledException){}}
try {await new VideoConverter(Path.Combine(root,"missing.exe")).ConvertAsync(rgb,output,new(),null,CancellationToken.None);throw new Exception("Expected missing encoder");}catch(FileNotFoundException){}
if(Directory.GetFiles(output,"*.partial.mp4").Length!=0)throw new Exception("Partial output remains");
if(args.Length>2) {
    var files=Directory.GetFiles(args[2],"*.dcm").Order().ToArray();int n=0;
    foreach(string path in files) {var info=DicomSource.ReadInfo(path);if(info.Frames>1)await Convert(path,"sample-"+(++n));}
}
File.WriteAllText(Path.Combine(root,"verification.local.json"),JsonSerializer.Serialize(new{Passed=true,Discovery=true,CancelCleanup=true,StaticSkipped=true,VariableRequiresManual=true,Records=records},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"PASS {records.Count} conversions; timing, duplicate names, discovery, cancellation, unchanged inputs");
static string ConvertHash(string path) {using var file=File.OpenRead(path);return System.Convert.ToHexString(SHA256.HashData(file));}
sealed class Immediate(Action<ConversionProgress> action):IProgress<ConversionProgress>{public void Report(ConversionProgress value)=>action(value);}
