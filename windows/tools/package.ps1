# Builds the release package for Windows: publishes the app and puts ScreenShotX.exe, the Windows
# App SDK files it loads for its ordinary windows, and LICENSE into
# ScreenShotX-<version>-windows-x64.zip, the name the update check looks for (spec 06 §6.7).
# Unpacked into one folder, the files are the program; nothing is installed on the machine.
# This is the ordinary build, without the self-test (see "Checking a release" in windows/README.md).
#
#   pwsh windows/tools/package.ps1 -Out <directory outside the repo>
#
# The version is the one in the project file; the program's version resource carries the same
# number, and the installer in the app refuses a package where the two differ. The script
# prints the package's SHA-256. GitHub computes the same value when the file is uploaded to a
# release and lists it as the asset's digest, which is what a running copy checks a download
# against; compare the two after uploading. Nothing is uploaded by this script.
param([Parameter(Mandatory)][string]$Out)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$project = Join-Path $root 'windows/src/ScreenShotX.App/ScreenShotX.App.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+(\.\d+){0,3}$') { throw "The project's version '$version' is not plain numbers; the app would not install it." }

$Out = [IO.Path]::GetFullPath($Out)
if ($Out.StartsWith([IO.Path]::GetFullPath($root) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose an output directory outside the repository: build products are not committed.'
}
$publish = Join-Path $Out 'publish'
$stage = Join-Path $Out 'package'
$zip = Join-Path $Out "ScreenShotX-$version-windows-x64.zip"
foreach ($old in $publish, $stage, $zip) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force $stage | Out-Null

dotnet publish $project -c Release -p:SelfTest=false -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $publish 'ScreenShotX.exe'
$built = (Get-Item $exe).VersionInfo
$expected = (($version -split '\.') + '0', '0', '0')[0..3] -join '.'
if ($built.FileVersion -ne $expected -or $built.ProductName -ne 'ScreenShotX') {
    throw "The built program says '$($built.ProductName)' $($built.FileVersion), expected ScreenShotX $expected."
}

# What is published but not needed: debugging symbols, metadata only a compiler reads, and the
# parts of the Windows App SDK the app does not use (WebView2, restart and push-notification
# helpers, background tasks). Of the per-language folders only those of the interface's
# languages stay; the Microsoft.UI.Xaml folder holds assets the controls load.
$dropFiles = '*.pdb', '*.winmd', 'Microsoft.Web.WebView2.Core.dll', 'WebView2Loader.dll', 'RestartAgent.exe',
    'PushNotificationsLongRunningTask.ProxyStub.dll', 'Microsoft.Windows.ApplicationModel.Background.UniversalBGTask.dll'
$keepFolders = 'Microsoft.UI.Xaml', 'en-us', 'zh-CN'
foreach ($file in Get-ChildItem $publish -File) {
    if (-not ($dropFiles | Where-Object { $file.Name -like $_ })) { Copy-Item $file.FullName $stage }
}
foreach ($folder in $keepFolders) {
    $from = Join-Path $publish $folder
    if (-not (Test-Path $from)) { throw "The published app has no $folder folder." }
    Copy-Item $from (Join-Path $stage $folder) -Recurse
}
Copy-Item (Join-Path $root 'LICENSE') $stage

# The app takes only plain names (letters, digits, '.', '-', '_') at most four levels deep, and no
# empty files: check here what it would refuse later.
$files = Get-ChildItem $stage -Recurse -File
foreach ($file in $files) {
    $name = [IO.Path]::GetRelativePath($stage, $file.FullName).Replace([IO.Path]::DirectorySeparatorChar, '/')
    if ($name -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*){0,3}$' -or $name.EndsWith('.')) { throw "The file name '$name' would be refused by the app." }
    if ($file.Length -eq 0) { throw "The file '$name' is empty; the app refuses empty entries." }
}

# Entry names with "/" between folders, as the zip format has them.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$unpacked = ($files | Measure-Object Length -Sum).Sum
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"Package: $zip"
"Size:    $((Get-Item $zip).Length) bytes, $($files.Count) files, $unpacked bytes unpacked"
"SHA-256: $hash"
