# DICOM to Video

Convert multi-frame DICOM images to MP4 locally on Windows 10/11 x64. The ZIP is portable and includes the runtime and encoder.

## Quick start

1. Download the Windows ZIP from [Releases](https://github.com/wxzhang0096/DicomToVideo/releases/latest), extract it, and run `DicomToVideo.exe`.
2. Import DICOM files or a folder, or drag them into the window. Select a row to preview its first frame.
3. Choose an output folder and select **Convert**.

The language menu in the top-right offers 简体中文, 繁體中文, and English. The app remembers your choice. **Windows default** follows the display language and falls back to English.

Each multi-frame DICOM produces one H.264 MP4. Single-frame files are listed and skipped. Automatic frame rate uses DICOM timing when available and the displayed fallback otherwise (initially 10 fps). Files with variable frame timing require a custom fixed rate.

The MP4 is a lossy display copy with no audio. It retains visible text and uses the source filename. The app keeps the original DICOM and adds a number to duplicate output names.

### 简体中文

解压后运行 `DicomToVideo.exe`，导入文件或文件夹，选择输出位置，再点「开始转换」。右上角可切换语言。每个多帧 DICOM 输出一个 MP4，单帧文件会跳过。可变帧间隔的文件需手动设置固定帧率。

### 繁體中文

解壓縮後執行 `DicomToVideo.exe`，匯入檔案或資料夾，選擇輸出位置，再按「開始轉換」。右上角可切換語言。每個多影格 DICOM 輸出一個 MP4，單張影像會略過。影格間隔不固定的檔案需手動設定固定幀率。

## Build

Use the .NET 10 SDK on Windows.

```powershell
dotnet build src/DicomToVideo.Desktop -c Release
```

The app uses WinForms and fo-dicom, with FFmpeg as a separate encoder. To build the portable ZIP, copy `Application/Tools/ffmpeg.exe` from the release ZIP to `vendor/release/ffmpeg.exe` and run `scripts/publish.ps1`. Use `-Dotnet` for a custom SDK path or `-VcRuntimeDirectory` to specify the x64 Visual C++ runtime. The release includes the encoder sources and build recipe as a separate download. Third-party terms are in [licenses](licenses/).
