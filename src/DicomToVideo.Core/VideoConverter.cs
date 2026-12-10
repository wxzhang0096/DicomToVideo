using System.Diagnostics;
using System.Globalization;

namespace DicomToVideo.Core;

public record ConversionOptions(bool AutomaticFps = true, double Fps = 10, int Crf = 18);
public record ConversionProgress(int Frame, int Frames);
public record ConversionResult(string OutputPath, int Frames, double Fps, int Width, int Height);

public sealed class VideoConverter(string encoderPath)
{
    public static double ResolveFps(ImageInfo info, ConversionOptions options)
    {
        if (options.AutomaticFps && info.Timing.Variable)
            throw ConversionErrors.Tag(new InvalidDataException("Variable timing requires a custom fixed frame rate."), ConversionError.VariableTiming);
        double fps = options.AutomaticFps ? info.Timing.Fps ?? options.Fps : options.Fps;
        if (!double.IsFinite(fps) || fps <= 0 || fps > 1000)
            throw ConversionErrors.Tag(new InvalidDataException("Frame rate must be greater than 0 and at most 1000."), ConversionError.InvalidRate);
        return fps;
    }
    public async Task<ConversionResult> ConvertAsync(string input, string outputDirectory, ConversionOptions options,
        IProgress<ConversionProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(encoderPath))
            throw ConversionErrors.Tag(new FileNotFoundException("The video encoder was not found."), ConversionError.EncoderMissing);
        var source = new DicomSource(input); var info = source.Info;
        if (info.Frames < 2)
            throw ConversionErrors.Tag(new InvalidDataException("Single-frame images are skipped."), ConversionError.SingleImage);
        double fps = ResolveFps(info, options);
        Directory.CreateDirectory(outputDirectory);
        string pending = Path.Combine(outputDirectory, ".d2v-" + Guid.NewGuid().ToString("N") + ".partial.mp4");
        using var process = new Process { StartInfo = new ProcessStartInfo(encoderPath) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true } };
        string[] args = ["-hide_banner", "-loglevel", "error", "-nostdin", "-f", "rawvideo", "-pixel_format", "bgra",
            "-video_size", $"{info.Width}x{info.Height}", "-framerate", fps.ToString("0.############", CultureInfo.InvariantCulture),
            "-i", "pipe:0", "-an", "-map_metadata", "-1", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2:0:0:black,setsar=1",
            "-c:v", "libx264", "-preset", "fast", "-crf", options.Crf.ToString(CultureInfo.InvariantCulture),
            "-threads", "2", "-pix_fmt", "yuv420p", "-fps_mode", "passthrough", "-movflags", "+faststart", "-n", pending];
        foreach (string a in args) process.StartInfo.ArgumentList.Add(a);
        Task? errors = null;
        try
        {
            if (!process.Start()) throw ConversionErrors.Tag(new IOException("Could not start the video encoder."), ConversionError.EncoderStart);
            // Drain diagnostic output without writing patient paths or pixel data to a log.
            errors = DrainAsync(process.StandardError);
            using var cancel = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
            for (int frame = 0; frame < info.Frames; frame++)
            {
                token.ThrowIfCancellationRequested();
                byte[] bgra = source.RenderBgra(frame);
                await process.StandardInput.BaseStream.WriteAsync(bgra, token);
                progress?.Report(new(frame + 1, info.Frames));
            }
            process.StandardInput.Close();
            await process.WaitForExitAsync(token); await errors;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(pending) || new FileInfo(pending).Length < 32)
                throw ConversionErrors.Tag(new IOException("The video encoder could not finish."), ConversionError.EncoderOutput);
            string stem = Path.GetFileNameWithoutExtension(input);
            if (string.IsNullOrWhiteSpace(stem)) stem = "video";
            for (int n = 0; ; n++)
            {
                string final = Path.Combine(outputDirectory, stem + (n == 0 ? "" : $"_{n + 1}") + ".mp4");
                try { File.Move(pending, final, false); return new(final, info.Frames, fps, (info.Width+1)/2*2, (info.Height+1)/2*2); }
                catch (IOException) when (File.Exists(final)) { }
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        finally
        {
            try { if (process.Id > 0 && !process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } } catch (InvalidOperationException) { }
            if (errors != null) await errors;
            if (File.Exists(pending)) File.Delete(pending);
        }
    }
    private static async Task DrainAsync(StreamReader reader) { char[] buffer = new char[2048]; while (await reader.ReadAsync(buffer) > 0) { } }
}
