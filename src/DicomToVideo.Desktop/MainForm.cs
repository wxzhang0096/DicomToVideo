using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using DicomToVideo.Core;

namespace DicomToVideo.Desktop;

internal sealed partial class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(25, 45, 63), Teal = Color.FromArgb(0, 130, 133), Muted = Color.FromArgb(101, 121, 139);
    private static readonly (string Code, string Name)[] LanguageOptions =
        [(LanguagePreference.SystemDefault, ""), ("zh-Hans", "简体中文"), ("zh-Hant", "繁體中文"), ("en", "English")];
    private readonly CultureInfo windowsLanguage = CultureInfo.CurrentUICulture;
    private readonly LanguagePreference preference;
    private Language language;
    private bool updatingLanguage;
    private readonly ComboBox languageChoice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true, BackgroundColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly PictureBox preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(16, 29, 42) };
    private readonly Label subtitle = Label("", 10), languageLabel = Label("", 9), previewTitle = Label("", 11, true), previewDetail = Label("", 9), status = Label("", 10);
    private readonly Label summary = Label("", 9), outputDetail = Label("", 9), privacyNote = Label("", 8);
    private readonly Label destinationLabel = Label("", 10, true), rateLabel = Label("", 10, true);
    private readonly Button addFiles = Button(), addFolder = Button(), remove = Button(), clear = Button(), browse = Button(), start = Button(true), cancel = Button(), openOutput = Button();
    private readonly CheckBox recursive = new() { Checked = true, AutoSize = true, Margin = new(12, 12, 12, 0) };
    private readonly ComboBox timing = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 288 };
    private readonly NumericUpDown fps = new() { DecimalPlaces = 3, Minimum = .001m, Maximum = 1000, Value = 10, Width = 95 };
    private readonly TextBox destination = new() { Dock = DockStyle.Fill };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Height = 6 };
    private readonly List<Item> items = [];
    private CancellationTokenSource? operation;
    private bool busy, closeWhenDone;
    private int previewVersion;
    private readonly SemaphoreSlim previewGate = new(1,1);
    private (string Key, object[] Args) statusMessage = ("Ready", []), previewMessage = ("PreviewEmpty", []);
    private sealed class Item(string path, ImageInfo? info, string state)
    {
        public string Path { get; } = path;
        public ImageInfo? Info { get; } = info;
        public string State { get; set; } = state;
        public ConversionError? Error { get; set; }
        public string Output { get; set; } = "";
        public DataGridViewRow Row { get; set; } = null!;
    }
    public MainForm(string[] args)
    {
        bool captureLanguages = args.Length == 5 && args[0] == "--capture-localization";
        preference = new(captureLanguages ? Path.GetFullPath(args[4]) : LanguagePreference.DefaultPath);
        string selectedLanguage = preference.Load();
        language = new(LanguagePreference.Resolve(selectedLanguage, windowsLanguage));
        Text = $"DICOM to Video · {Application.ProductVersion.Split('+')[0]}"; ClientSize = new(1180, 760); MinimumSize = new(960, 660);
        BackColor = Color.FromArgb(242, 246, 249); ForeColor = Ink; Font = new("Microsoft JhengHei UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        Build(); AllowDrop = true;
        StyleCombo(timing);
        StyleCombo(languageChoice);
        languageChoice.Items.AddRange(LanguageOptions.Select(o => (object)o.Name).ToArray());
        languageChoice.SelectedIndex = Array.FindIndex(LanguageOptions, o => o.Code == selectedLanguage);
        ApplyLanguage(selectedLanguage);
        languageChoice.SelectedIndexChanged += (_, _) =>
        {
            if (updatingLanguage || languageChoice.SelectedIndex < 0) return;
            string choice = LanguageOptions[languageChoice.SelectedIndex].Code;
            ApplyLanguage(choice);
            preference.Save(choice);
        };
        addFiles.Click += async (_, _) => { using var d = new OpenFileDialog { Title = T("FileTitle"), Multiselect = true, Filter = T("FileFilter") }; if (d.ShowDialog(this) == DialogResult.OK) await ImportAsync(d.FileNames, true); };
        addFolder.Click += async (_, _) => { using var d = new FolderBrowserDialog { Description = T("FolderTitle"), UseDescriptionForTitle = true }; if (d.ShowDialog(this) == DialogResult.OK) await ImportAsync([d.SelectedPath], false); };
        DragEnter += (_, e) => { if (!busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += async (_, e) => { if (!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] paths) await ImportAsync(paths, false); };
        remove.Click += (_, _) => { foreach (DataGridViewRow row in grid.SelectedRows) { items.Remove((Item)row.Tag!); grid.Rows.Remove(row); } UpdateSummary(); };
        clear.Click += (_, _) => { items.Clear(); grid.Rows.Clear(); UpdateSummary(); };
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog { Description = T("DestinationTitle"), UseDescriptionForTitle = true }; if (d.ShowDialog(this) == DialogResult.OK) destination.Text = d.SelectedPath; };
        start.Click += async (_, _) => await ConvertAsync();
        cancel.Click += (_, _) => { operation?.Cancel(); cancel.Enabled = false; SetStatus("Cancelling"); };
        openOutput.Click += (_, _) => { if (Directory.Exists(destination.Text)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { destination.Text }, UseShellExecute = true }); };
        grid.SelectionChanged += async (_, _) => await PreviewAsync();
        timing.SelectedIndexChanged += (_, _) => UpdateTiming(); fps.ValueChanged += (_, _) => UpdateTiming();
        FormClosing += (_, e) => { if (busy) { e.Cancel = true; closeWhenDone = true; operation?.Cancel(); } else { previewVersion++; preview.Image?.Dispose(); } };
        Shown += async (_, _) => {
            if ((args.Length >= 3 && args[0] == "--capture") || captureLanguages) {
                try {
                    await ImportAsync([args[1]], false);
                    if (args.Length >= 4)
                    {
                        destination.Text = args[3];
                        await ConvertAsync();
                    }
                    if (grid.Rows.Count > 0) { grid.ClearSelection(); grid.Rows[0].Selected = true; }
                    await PreviewAsync();
                    if (captureLanguages)
                    {
                        CaptureLanguages(args[2], selectedLanguage);
                        Close();
                        return;
                    }
                    await Task.Delay(900);
                    using var bmp = new Bitmap(Width, Height); DrawToBitmap(bmp, new(Point.Empty, Size)); bmp.Save(args[2], ImageFormat.Png);
                    Size = new(980, 690); await Task.Delay(150);
                    using var small = new Bitmap(Width, Height); DrawToBitmap(small, new(Point.Empty, Size)); small.Save(args[2] + ".small.png", ImageFormat.Png);
                    File.WriteAllText(args[2]+".json", System.Text.Json.JsonSerializer.Serialize(new { Imported=items.Count, Completed=items.Count(i=>i.Output.Length>0), Failed=items.Count(i=>i.State=="StateFailed"), Static=items.Count(i=>i.Info?.Frames==1), TimingSelection=timing.SelectedIndex, TimingText=timing.Text, Progress=progress.Value }));
                    Close();
                } catch { Environment.ExitCode = 1; Close(); }
            }
        };
    }
    private static Label Label(string text, float size, bool bold = false) => new() { Text = text, AutoSize = true, ForeColor = bold ? Ink : Muted, Font = new("Microsoft JhengHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new(0, 4, 8, 4) };
    private static Button Button(bool primary = false) { var b = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Height = 38, MinimumSize = new(90, 38), FlatStyle = FlatStyle.Flat, BackColor = primary ? Teal : Color.White, ForeColor = primary ? Color.White : Ink, Padding = new(10, 4, 10, 4), Margin = new(0, 0, 8, 0) }; b.FlatAppearance.BorderColor = Color.FromArgb(213, 226, 233); return b; }
    private static void StyleCombo(ComboBox combo)
    {
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, combo.Items[e.Index]?.ToString(), combo.Font, e.Bounds, e.ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        };
    }
    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new(24), Margin = Padding.Empty };
        root.ColumnStyles.Add(new(SizeType.Percent,100));
        foreach (var s in new[] {new RowStyle(SizeType.Absolute,83),new RowStyle(SizeType.Absolute,54),new RowStyle(SizeType.Percent,100),new RowStyle(SizeType.Absolute,132),new RowStyle(SizeType.Absolute,76)}) root.RowStyles.Add(s);
        Controls.Add(root);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));
        var heading = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        heading.Controls.Add(Label("DICOM  →  Video", 25, true));
        heading.Controls.Add(subtitle);
        var languageBar = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, WrapContents = false };
        languageBar.Controls.AddRange([languageLabel, languageChoice]);
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(languageBar, 1, 0);
        root.Controls.Add(header, 0, 0);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; toolbar.Controls.AddRange([addFiles,addFolder,remove,clear,recursive]); root.Controls.Add(toolbar,0,1);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        body.ColumnStyles.Add(new(SizeType.Percent,65)); body.ColumnStyles.Add(new(SizeType.Percent,35)); body.RowStyles.Add(new(SizeType.Percent,100)); root.Controls.Add(body,0,2);
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle = new() { BackColor = Color.FromArgb(228,238,242), ForeColor=Ink, Font=new(Font,FontStyle.Bold), SelectionBackColor=Color.FromArgb(228,238,242) };
        grid.DefaultCellStyle = new() { BackColor=Color.White, ForeColor=Ink, SelectionBackColor=Color.FromArgb(220,243,240), SelectionForeColor=Ink, Padding=new(3) };
        grid.RowTemplate.Height = 36; grid.ColumnHeadersHeight = 38; grid.GridColor = Color.FromArgb(234,239,243);
        foreach (var (name,weight) in new[] {("file",34f),("size",17f),("frames",11f),("timing",21f),("status",30f)}) { int c=grid.Columns.Add(name, ""); grid.Columns[c].FillWeight=weight; grid.Columns[c].SortMode=DataGridViewColumnSortMode.NotSortable; }
        grid.Margin = new(0,0,16,0); body.Controls.Add(grid,0,0);
        var right = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,BackColor=Color.White,Padding=new(12),Margin=Padding.Empty };
        right.ColumnStyles.Add(new(SizeType.Percent,100)); right.RowStyles.Add(new(SizeType.Absolute,30));right.RowStyles.Add(new(SizeType.Percent,100));right.RowStyles.Add(new(SizeType.Absolute,46));right.RowStyles.Add(new(SizeType.Absolute,36));
        right.Controls.Add(previewTitle,0,0);right.Controls.Add(preview,0,1);previewDetail.Dock=DockStyle.Fill;previewDetail.AutoSize=false;right.Controls.Add(previewDetail,0,2);
        privacyNote.Dock=DockStyle.Fill;privacyNote.AutoSize=false;right.Controls.Add(privacyNote,0,3);body.Controls.Add(right,1,0);
        var settings = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=3,Padding=new(0,16,0,0),Margin=Padding.Empty };
        settings.ColumnStyles.Add(new(SizeType.Absolute,112));settings.ColumnStyles.Add(new(SizeType.Percent,100));settings.ColumnStyles.Add(new(SizeType.Absolute,100));
        settings.RowStyles.Add(new(SizeType.Absolute,38));settings.RowStyles.Add(new(SizeType.Absolute,38));settings.RowStyles.Add(new(SizeType.Absolute,30));
        settings.Controls.Add(destinationLabel,0,0);settings.Controls.Add(destination,1,0);settings.Controls.Add(browse,2,0);
        settings.Controls.Add(rateLabel,0,1);
        var speed=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};speed.Controls.AddRange([timing,fps,Label("fps",9)]);settings.Controls.Add(speed,1,1);settings.Controls.Add(outputDetail,1,2);
        root.Controls.Add(settings,0,3);
        var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=3,Margin=Padding.Empty};footer.ColumnStyles.Add(new(SizeType.Percent,100));footer.ColumnStyles.Add(new(SizeType.Absolute,180));footer.ColumnStyles.Add(new(SizeType.Absolute,100));footer.ColumnStyles.Add(new(SizeType.Absolute,150));
        footer.RowStyles.Add(new(SizeType.Absolute,22));footer.RowStyles.Add(new(SizeType.Percent,100));footer.RowStyles.Add(new(SizeType.Absolute,6));
        footer.Controls.Add(summary,0,0);footer.Controls.Add(status,0,1);status.AutoSize=false;status.Dock=DockStyle.Fill;status.AutoEllipsis=true;
        footer.Controls.Add(openOutput,1,1);footer.Controls.Add(cancel,2,1);footer.Controls.Add(start,3,1);footer.Controls.Add(progress,0,2);footer.SetColumnSpan(progress,4);root.Controls.Add(footer,0,4);
        SetBusy(false);
    }
    private void SetBusy(bool value)
    {
        busy=value; foreach(Control c in new Control[]{addFiles,addFolder,remove,clear,browse,destination,timing,fps,recursive,languageChoice}) c.Enabled=!value;
        start.Enabled=!value && items.Any(i=>i.Info?.Frames>1);cancel.Enabled=value;cancel.Visible=value;
    }

    private string T(string key, params object[] args) => language.Get(key, args);

    private void SetStatus(string key, params object[] args)
    {
        statusMessage = (key, args);
        status.Text = T(key, args);
    }

    private void SetPreview(string key, params object[] args)
    {
        previewMessage = (key, args);
        RefreshPreviewText();
    }

    private void RefreshPreviewText()
    {
        var (key, args) = previewMessage;
        previewDetail.Text = key == "PreviewInfo" && args[0] is ImageInfo info
            ? T(key, info.Width, info.Height, info.Frames, info.Frames == 1 ? T("PreviewStill") : T($"Timing_{info.Timing.Source}"))
            : T(key, args);
    }

    private void ApplyLanguage(string choice)
    {
        updatingLanguage = true;
        SuspendLayout();
        try
        {
            language = new(LanguagePreference.Resolve(choice, windowsLanguage));
            var bindings = new (Control Control, string Text)[]
            {
                (subtitle, "Subtitle"), (languageLabel, "Language"), (previewTitle, "Preview"),
                (addFiles, "AddFiles"), (addFolder, "AddFolder"), (remove, "Remove"), (clear, "Clear"),
                (browse, "Browse"), (start, "Start"), (cancel, "Cancel"), (openOutput, "OpenOutput"),
                (recursive, "Recursive"), (destinationLabel, "Destination"), (rateLabel, "PlaybackRate"),
                (privacyNote, "PrivacyNote"), (outputDetail, "OutputDetail")
            };
            foreach (var (control, key) in bindings) control.Text = T(key);
            languageChoice.AccessibleName = languageLabel.Text;
            timing.AccessibleName = fps.AccessibleName = rateLabel.Text;
            destination.AccessibleName = destinationLabel.Text;
            destination.PlaceholderText = T("DestinationPlaceholder");

            int currentLanguage = languageChoice.SelectedIndex;
            languageChoice.Items[0] = T("SystemLanguage");
            languageChoice.SelectedIndex = currentLanguage;
            int rateMode = Math.Max(0, timing.SelectedIndex);
            timing.Items.Clear();
            timing.Items.AddRange([T("AutomaticRate"), T("ManualRate")]);
            timing.SelectedIndex = rateMode;

            foreach (var (name, key) in new[] { ("file", "FileColumn"), ("size", "SizeColumn"), ("frames", "FrameColumn"),
                       ("timing", "RateColumn"), ("status", "StatusColumn") })
                grid.Columns[name]!.HeaderText = T(key);

            foreach (Item item in items) UpdateRowState(item);
            UpdateTiming();
            UpdateSummary();
            status.Text = T(statusMessage.Key, statusMessage.Args);
            RefreshPreviewText();
        }
        finally
        {
            ResumeLayout(true);
            updatingLanguage = false;
        }
    }

    private void UpdateSummary()
    {
        summary.Text = T("Summary", items.Count, items.Count(i => i.Info?.Frames > 1), items.Count(i => i.Info?.Frames == 1));
        summary.AccessibleName = summary.Text;
        if (!busy) SetBusy(false);
    }

    private void UpdateRowState(Item item)
    {
        var cell = item.Row.Cells["status"];
        cell.Value = T(item.State);
        cell.ToolTipText = item.Error is ConversionError error ? T($"Error_{error}")
            : item.State == "StateDone" ? Path.GetFileName(item.Output) : "";
    }

    private string TimingText(ImageInfo? info)
    {
        if (info == null || info.Frames == 1) return "—";
        if (timing.SelectedIndex == 1) return T("ManualRateValue", fps.Value);
        if (info.Timing.Variable) return T("NeedsManualRate");
        return info.Timing.Fps is double rate ? rate.ToString("0.###", language.Culture) + " fps" : T("DefaultRateValue", fps.Value);
    }

    private void UpdateTiming()
    {
        foreach(var item in items) item.Row.Cells["timing"].Value=TimingText(item.Info);
    }
    private async Task ImportAsync(string[] paths, bool explicitFiles)
    {
        if(busy)return; operation=new();SetBusy(true);int skipped=0;bool recurse=recursive.Checked;
        SetStatus("Scanning");progress.Style=ProgressBarStyle.Marquee;
        var known=items.Select(i=>i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var report = new Progress<Item>(item =>
        {
            string size = item.Info is { } info ? $"{info.Width} × {info.Height}" : "—";
            int index = grid.Rows.Add(Path.GetFileName(item.Path), size, item.Info?.Frames.ToString() ?? "—", TimingText(item.Info), T(item.State));
            item.Row = grid.Rows[index];
            item.Row.Tag = item;
            item.Row.Cells["file"].ToolTipText = item.Path;
            items.Add(item);
            UpdateRowState(item);
            UpdateSummary();
        });
        try {
            await Task.Run(()=> {
                foreach(string path in FileDiscovery.Expand(paths,recurse)) {
                    operation.Token.ThrowIfCancellationRequested();if(!known.Add(path))continue;
                    try {var info=DicomSource.ReadInfo(path);((IProgress<Item>)report).Report(new(path,info,info.Frames==1?"StateStill":"StateWaiting"));}
                    catch (Exception exception)
                    {
                        if (explicitFiles || Path.GetExtension(path).ToLowerInvariant() is ".dcm" or ".dicom")
                            ((IProgress<Item>)report).Report(new(path, null, "StateUnreadable") { Error = ConversionErrors.GetCode(exception) });
                        else skipped++;
                    }
                }
            },operation.Token);
            if (skipped > 0) SetStatus("ImportDoneSkipped", skipped);
            else SetStatus("ImportDone");
        } catch(OperationCanceledException){SetStatus("ImportStopped");} catch {SetStatus("ImportPartial");}
        finally {progress.Style=ProgressBarStyle.Continuous;progress.Value=0;SetBusy(false);operation.Dispose();operation=null;if(closeWhenDone)Close();}
    }
    private async Task PreviewAsync()
    {
        int version=++previewVersion;var item=grid.SelectedRows.Count>0?grid.SelectedRows[0].Tag as Item:null;
        preview.Image?.Dispose();preview.Image=null;SetPreview("PreviewEmpty");
        if(item?.Info==null)return;
        SetPreview("PreviewLoading");
        await previewGate.WaitAsync();
        try {
            if(version!=previewVersion || IsDisposed)return;
            var bitmap=await Task.Run(()=> {
                var src=new DicomSource(item.Path);var bytes=src.RenderBgra(0);var bmp=new Bitmap(src.Info.Width,src.Info.Height,PixelFormat.Format32bppArgb);
                var data=bmp.LockBits(new(0,0,bmp.Width,bmp.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try {Marshal.Copy(bytes,0,data.Scan0,bytes.Length);}finally{bmp.UnlockBits(data);}return bmp;
            });
            if(version!=previewVersion || IsDisposed){bitmap.Dispose();return;}
            preview.Image=bitmap;SetPreview("PreviewInfo", item.Info);
        } catch {if(version==previewVersion&&!IsDisposed)SetPreview("PreviewError");}
        finally {previewGate.Release();}
    }
    private async Task ConvertAsync()
    {
        if(busy)return;
        if(string.IsNullOrWhiteSpace(destination.Text)){SetStatus("ChooseDestination");return;}
        var jobs=items.Where(i=>i.Info?.Frames>1).ToArray();if(jobs.Length==0)return;
        var opts=new ConversionOptions(timing.SelectedIndex==0,(double)fps.Value);string folder;
        try {folder=Path.GetFullPath(destination.Text);Directory.CreateDirectory(folder);}catch{SetStatus("DestinationError");return;}
        operation=new();SetBusy(true);int complete=0,failed=0;progress.Value=0;
        var converter=new VideoConverter(Path.Combine(AppContext.BaseDirectory,"Tools","ffmpeg.exe"));
        try {
            for(int j=0;j<jobs.Length;j++) {
                operation.Token.ThrowIfCancellationRequested();
                var item = jobs[j];
                int index = j;
                item.State = "StateConverting";
                item.Error = null;
                item.Output = "";
                UpdateRowState(item);
                var p = new Progress<ConversionProgress>(v =>
                {
                    progress.Value = Math.Clamp((int)(100.0 * (index + v.Frame / (double)v.Frames) / jobs.Length), 0, 100);
                    SetStatus("FrameProgress", index + 1, jobs.Length, v.Frame, v.Frames);
                });
                try {
                    var result=await Task.Run(()=>converter.ConvertAsync(item.Path,folder,opts,p,operation.Token));
                    item.Output = result.OutputPath;
                    item.State = "StateDone";
                    complete++;
                }
                catch (OperationCanceledException)
                {
                    item.State = "StateCancelled";
                    UpdateRowState(item);
                    throw;
                }
                catch (Exception exception)
                {
                    item.State = "StateFailed";
                    item.Error = ConversionErrors.GetCode(exception);
                    failed++;
                }
                UpdateRowState(item);
            }
            progress.Value=100;
            if (failed > 0) SetStatus("ConvertDoneFailed", complete, failed);
            else SetStatus("ConvertDone", complete);
        } catch(OperationCanceledException){SetStatus("ConvertCancelled", complete);}
        finally {SetBusy(false);operation.Dispose();operation=null;if(closeWhenDone)Close();}
    }
}
