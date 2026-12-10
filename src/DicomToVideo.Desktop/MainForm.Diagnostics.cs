using System.Drawing.Imaging;
using System.Text.Json;

namespace DicomToVideo.Desktop;

internal sealed partial class MainForm
{
    private void CaptureLanguages(string output, string initialChoice)
    {
        string initialCulture = language.Culture.Name;
        var records = new List<object>();
        var existingRows = items.ToArray();
        string existingDestination = destination.Text;
        timing.SelectedIndex = 1;
        fps.Value = 12.5m;

        for (int index = 0; index < LanguageOptions.Length; index++)
        {
            languageChoice.SelectedIndex = index;
            string choice = LanguageOptions[index].Code;
            if (preference.Load() != choice || timing.SelectedIndex != 1 || fps.Value != 12.5m ||
                destination.Text != existingDestination || !existingRows.SequenceEqual(items))
                throw new InvalidOperationException("Language switch changed the conversion settings or failed to save the preference.");

            records.Add(new
            {
                Choice = choice,
                Culture = language.Culture.Name,
                MainButton = start.Text,
                FolderButton = addFolder.Text,
                Summary = summary.Text,
                Status = status.Text,
                Preview = previewDetail.Text,
                RateMode = timing.Text,
                Rows = items.Select(item => new
                {
                    State = item.Row.Cells["status"].Value as string,
                    Detail = item.State == "StateFailed" ? item.Row.Cells["status"].ToolTipText : null
                }).ToArray()
            });
            if (index == 0) continue;
            using var capture = new Bitmap(Width, Height);
            DrawToBitmap(capture, new(Point.Empty, Size));
            capture.Save(output + "." + choice + ".png", ImageFormat.Png);
        }

        File.WriteAllText(output + ".json", JsonSerializer.Serialize(new
        {
            InitialChoice = initialChoice, InitialCulture = initialCulture,
            WindowsCulture = windowsLanguage.Name, Progress = progress.Value, Locales = records
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
