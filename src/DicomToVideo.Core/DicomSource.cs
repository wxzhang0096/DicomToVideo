using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.Imaging.Codec;
using FellowOakDicom.Imaging.NativeCodec;
using Microsoft.Extensions.DependencyInjection;

namespace DicomToVideo.Core;

public enum TimingSource { Missing, FrameTimeVector, VariableFrameTimeVector, FrameTime, RecommendedDisplayRate, CineRate }
public record Timing(double? Fps, TimingSource Source)
{
    public bool Variable => Source == TimingSource.VariableFrameTimeVector;
}
public record ImageInfo(int Width, int Height, int Frames, Timing Timing);

public sealed class DicomSource
{
    private static readonly Lazy<bool> Setup = new(() => {
        new DicomSetupBuilder().RegisterServices(s => s.AddFellowOakDicom().AddTranscoderManager<NativeTranscoderManager>()).Build();
        NativeTranscoderManager.MemoryBufferThreshold = int.MaxValue;
        return true;
    });
    private readonly DicomImage image;
    public ImageInfo Info { get; }
    public DicomSource(string path)
    {
        _ = Setup.Value;
        var ds = DicomFile.Open(path, FileReadOption.ReadLargeOnDemand).Dataset;
        Info = Inspect(ds);
        image = new DicomImage(ds) { CacheMode = CacheType.None, ShowOverlays = true };
    }
    public static ImageInfo ReadInfo(string path)
    {
        _ = Setup.Value;
        return Inspect(DicomFile.Open(path, FileReadOption.ReadLargeOnDemand).Dataset);
    }
    public static ImageInfo Inspect(DicomDataset ds)
    {
        int w = ds.GetSingleValueOrDefault<ushort>(DicomTag.Columns, 0), h = ds.GetSingleValueOrDefault<ushort>(DicomTag.Rows, 0);
        int frames = ds.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1);
        if (w <= 0 || h <= 0 || frames <= 0 || !ds.Contains(DicomTag.PixelData))
            throw ConversionErrors.Tag(new InvalidDataException("No readable pixel data."), ConversionError.NoPixels);
        if (DicomPixelData.Create(ds).NumberOfFrames != frames)
            throw ConversionErrors.Tag(new InvalidDataException("Frame count does not match pixel data."), ConversionError.FrameCount);
        return new(w, h, frames, ReadTiming(ds, frames));
    }
    public static Timing ReadTiming(DicomDataset ds, int frames)
    {
        try {
            if (ds.TryGetValues<double>(DicomTag.FrameTimeVector, out var vector) && vector.Length == frames && frames > 1
                && vector[0] == 0 && vector.Skip(1).All(v => double.IsFinite(v) && v > 0))
            {
                double mean = vector.Skip(1).Average();
                if (vector.Skip(1).Any(v => Math.Abs(v - mean) > Math.Max(.001, mean * .0001)))
                    return new(null, TimingSource.VariableFrameTimeVector);
                return new(1000 / mean, TimingSource.FrameTimeVector);
            }
        } catch (DicomDataException) { }
        foreach (var (tag, milliseconds, source) in new[] {
            (DicomTag.FrameTime, true, TimingSource.FrameTime),
            (DicomTag.RecommendedDisplayFrameRate, false, TimingSource.RecommendedDisplayRate),
            (DicomTag.CineRate, false, TimingSource.CineRate) })
        {
            try {
                if (ds.TryGetSingleValue<double>(tag, out double value) && double.IsFinite(value) && value > 0)
                    return new(milliseconds ? 1000 / value : value, source);
            } catch (DicomDataException) { }
        }
        return new(null, TimingSource.Missing);
    }
    public byte[] RenderBgra(int frame)
    {
        if (frame < 0 || frame >= Info.Frames) throw new ArgumentOutOfRangeException(nameof(frame));
        using var rendered = image.RenderImage(frame);
        byte[] bytes = rendered.AsBytes();
        if (bytes.Length != checked(Info.Width * Info.Height * 4))
            throw ConversionErrors.Tag(new InvalidDataException("Decoded frame dimensions do not match."), ConversionError.FrameDimensions);
        return bytes;
    }
}
