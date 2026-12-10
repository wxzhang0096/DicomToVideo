param(
    [string]$Dotnet = 'dotnet.exe',
    [string]$VcRuntimeDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../dist'),
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Dotnet = (Get-Command $Dotnet -CommandType Application).Source
$project = Join-Path $root 'src/DicomToVideo.Desktop/DicomToVideo.Desktop.csproj'
[xml]$projectFile = Get-Content -LiteralPath $project -Raw
$version = $projectFile.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Set Version to major.minor.patch in the desktop project.' }
$target = Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) "DicomToVideo-$version-win-x64"
$archive = "$target.zip"
$application = Join-Path $target 'Application'
$env:DOTNET_CLI_HOME = Join-Path $root '.cli-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$encoder = Join-Path $root 'vendor/release/ffmpeg.exe'
if (!(Test-Path -LiteralPath $encoder -PathType Leaf)) { throw 'Place the Windows x64 release encoder at vendor/release/ffmpeg.exe first.' }
$encoderNotice = Get-Content -LiteralPath (Join-Path $root 'licenses/FFmpeg-build.txt') -TotalCount 1
if ($encoderNotice -notmatch '^SHA256: ([0-9a-f]{64})$' -or (Get-FileHash -LiteralPath $encoder).Hash -ne $Matches[1]) {
    throw 'The encoder does not match the SHA256 in licenses/FFmpeg-build.txt.'
}
if (!$VcRuntimeDirectory) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        foreach ($installation in (& $vswhere -sort -products '*' -property installationPath)) {
            $redist = Join-Path $installation 'VC/Redist/MSVC'
            if (!(Test-Path -LiteralPath $redist)) { continue }
            $VcRuntimeDirectory = Get-ChildItem -LiteralPath $redist -Directory |
                Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending |
                ForEach-Object {
                    Get-ChildItem -Path (Join-Path $_.FullName 'x64/Microsoft.VC*.CRT') -Directory -ErrorAction SilentlyContinue
                } | Select-Object -First 1 -ExpandProperty FullName
            if ($VcRuntimeDirectory) { break }
        }
    }
}
$runtimeDlls = @('msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll')
if (!$VcRuntimeDirectory -or ($runtimeDlls | Where-Object { !(Test-Path -LiteralPath (Join-Path $VcRuntimeDirectory $_) -PathType Leaf) })) {
    throw 'Install Visual Studio Build Tools with the x64 C++ runtime, or specify -VcRuntimeDirectory.'
}
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath "$archive.sha256")) { throw "A package already exists for version $version." }
if (!$NoRestore) {
    & $Dotnet restore $project --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
}
New-Item -ItemType Directory -Force -Path $application,(Join-Path $application 'Tools'),(Join-Path $target 'Licenses') | Out-Null
& $Dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o $application
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
Copy-Item -LiteralPath $encoder -Destination (Join-Path $application 'Tools/ffmpeg.exe')
foreach ($dll in $runtimeDlls) { Copy-Item -LiteralPath (Join-Path $VcRuntimeDirectory $dll) -Destination $application }
$runtime = (Get-Content (Join-Path $application 'DicomToVideo.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App' | Select-Object -ExpandProperty version
$template = Join-Path (Split-Path -Parent ([IO.Path]::GetFullPath($Dotnet))) "packs/Microsoft.NETCore.App.Host.win-x64/$runtime/runtimes/win-x64/native/apphost.exe"
$hostProject = Join-Path $root 'tools/PackageHost'
if (!$NoRestore) {
    & $Dotnet restore $hostProject --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Launcher restore failed' }
}
& $Dotnet run --project $hostProject -c Release --no-restore -- $template $target
if ($LASTEXITCODE -ne 0) { throw 'Launcher build failed' }
Remove-Item -LiteralPath (Join-Path $application 'DicomToVideo.exe')
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $target
Get-ChildItem (Join-Path $root 'licenses') -File | Copy-Item -Destination (Join-Path $target 'Licenses')
Compress-Archive -LiteralPath $target -DestinationPath $archive
$hash = Get-FileHash -LiteralPath $archive
Set-Content -LiteralPath "$archive.sha256" -Value ($hash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($archive)) -Encoding ascii
Write-Output $archive
