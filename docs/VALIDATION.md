# Validation

## 0.1.1 — Interface languages

- Verified the final ZIP in a path containing Chinese characters and spaces. On Windows with a `zh-CN` display language, a fresh launch selected Simplified Chinese. Switching to English was remembered across a restart, and choosing Windows default restored Simplified Chinese.
- Switched through Simplified Chinese, Traditional Chinese and English on a populated queue. Buttons, column headers, preview information, conversion results and a variable-frame-rate error updated while the file list, output location and custom rate were retained. All 74 resource keys and format placeholders match across locales.
- The extracted app exported a synthetic MP4 byte-for-byte identical to the validated reference. The conversion regression suite decoded all 24 outputs (162 frames) and verified video timing and dimensions, including checks for duplicate names and cancellation. The ZIP integrity check confirmed both language resource assemblies and no imaging data.
- The public release uses a minimal FFmpeg 7.1.5 build with x264. The same 24-video regression passed using this encoder, with the outputs decoded separately. The matching source archives and recipe ship as a separate Release asset.
- Evidence: `artifacts/i18n-validation/first-launch.json`, `artifacts/i18n-validation/restart.json`, `artifacts/i18n-validation/package-verification.json`, and `artifacts/check-0.1.1/independent-video-verification.json`.

## 0.1.0 (2026-12-10)

### Conversion

- The existing 20 original DICOM files contain 10 multi-frame files (933 frames) and 10 single-frame files. All 10 multi-frame files converted successfully; source SHA256 before/after conversion matched. Static images are skipped by the desktop queue.
- The previous project's 14 generated format fixtures (42 frames) also converted successfully: RGB, planar RGB, MONOCHROME1/2, 8/16-bit including signed 12-bit samples, big endian, RLE, JPEG, JPEG-LS, JPEG 2000, YBR and rescale/window settings. This is sample coverage, not universal DICOM compatibility certification.
- New synthetic checks cover RGB color order, 16-bit grayscale rendering, JPEG 2000, odd dimensions/padding, fractional frame rates, missing timing fallback, constant Frame Time Vector, custom fixed FPS, duplicate output filenames, recursive discovery, duplicate paths, pre-cancellation and cancellation after frame 3. Variable Frame Time Vector requires manual FPS; single-frame conversion and missing encoder are rejected. Cancellation leaves no partial output. Completed outputs and existing files remain intact.
- Across three test runs, 54 output videos / 1,335 frames were independently decoded with FFmpeg. Counts include repeated small synthetic fixtures. Video frame count, monotonic timestamps, duration and dimensions matched the expected result in every run.
- Known RGB synthetic colors were reconstructed independently and checked for channel order. RGB/gray/odd-size/JPEG 2000 synthetic videos had mean absolute error below 6 levels on an 8-bit scale relative to rendered source frames; MP4 output is intentionally lossy, not pixel-identical DICOM preservation.
- Independent test output decoding uses FFmpeg, which is also the encoder, so this is not an independent H.264 implementation or a test of every external player.

### Desktop / package

- Release build and portable x64 package produced successfully. Root executable launches bundled runtime/dependencies from Application; no Python or separately installed .NET required.
- From a ZIP extracted into a Chinese-and-space path, with DOTNET_ROOT set to a nonexistent directory: import 4 synthetic files, convert 2 videos, skip one static image, list one invalid file, preview and exit succeeded. Repeated conversion created suffixed filenames and preserved previous outputs.
- Actual window checked on the Windows desktop; the frame-rate selection is visible and contains the automatic/default option. The folder picker opens. Full folder enumeration/import/convert paths were exercised by the application's QA entry point; no claim of manual end-to-end testing of every OS picker or drag/drop path.
- Layout captured at 1180×760 client size and a 980×690 outer window. WinForms DrawToBitmap does not capture native combo-box text reliably; live desktop capture confirmed the text displays normally. Runtime evidence reports selected mode 0, correct label text and 100% final progress.
- Package SHA256, ZIP CRC, extracted bytes, notices and absence of DICOM/test media/development files are checked before handoff.

### Limits

Windows 11 development-machine validation only. Windows 10, hospital endpoint restrictions and other display scaling configurations need target-machine trial. Single-frame series assembly, audio, variable-rate preservation, diagnostic fidelity, non-square physical spacing resampling and universal DICOM support are not implemented. MPEG/video transfer syntaxes may require a separate conversion path.

Machine-local evidence (excluded from source control and packages): artifacts/check-02, artifacts/check-original, artifacts/check-formats, artifacts/ui-release.png.json and artifacts/package-verification.json. Test images are synthetic or existing local samples; no imaging data is uploaded.
