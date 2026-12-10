using System.Globalization;
using System.Resources;

namespace DicomToVideo.Desktop;

internal sealed class LanguagePreference(string path)
{
    public const string SystemDefault = "system";
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DicomToVideo", "language.txt");

    public string Load()
    {
        try
        {
            string value = File.ReadAllText(path).Trim();
            if (value is "en" or "zh-Hans" or "zh-Hant") return value;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return SystemDefault;
    }

    public void Save(string value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, value);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static CultureInfo Resolve(string choice, CultureInfo windowsLanguage)
    {
        if (choice is "en" or "zh-Hans" or "zh-Hant") return CultureInfo.GetCultureInfo(choice);
        for (CultureInfo culture = windowsLanguage; culture.Name.Length > 0; culture = culture.Parent)
        {
            if (culture.Name is "zh-Hans" or "zh-Hant") return culture;
        }
        return CultureInfo.GetCultureInfo(windowsLanguage.TwoLetterISOLanguageName == "zh" ? "zh-Hans" : "en");
    }
}

internal sealed class Language(CultureInfo culture)
{
    private static readonly ResourceManager Resources = new("DicomToVideo.Desktop.Strings", typeof(Language).Assembly);
    public CultureInfo Culture { get; } = culture;

    public string Get(string key, params object[] args)
    {
        string text = Resources.GetString(key, Culture) ?? throw new MissingManifestResourceException(key);
        return args.Length == 0 ? text : string.Format(Culture, text, args);
    }
}
