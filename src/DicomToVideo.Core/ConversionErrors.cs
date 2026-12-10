namespace DicomToVideo.Core;

public enum ConversionError
{
    Unknown, NoPixels, FrameCount, FrameDimensions, VariableTiming, InvalidRate,
    EncoderMissing, EncoderStart, EncoderOutput, SingleImage
}

// Keep the exception types for existing callers and provide a stable code for localized UI messages.
public static class ConversionErrors
{
    private const string CodeKey = "DicomToVideo.ConversionError";

    internal static Exception Tag(Exception exception, ConversionError code)
    {
        exception.Data[CodeKey] = code;
        return exception;
    }

    public static ConversionError GetCode(Exception exception) =>
        exception.Data[CodeKey] is ConversionError code ? code : ConversionError.Unknown;
}
