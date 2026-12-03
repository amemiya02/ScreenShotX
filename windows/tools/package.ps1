# Builds the release package for Windows: publishes the app and puts ScreenShotX.exe and LICENSE
# into ScreenShotX-<version>-windows-x64.zip, the name the update check looks for (spec 06 §6.7).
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

dotnet publish $project -c Release -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $publish 'ScreenShotX.exe'
$built = (Get-Item $exe).VersionInfo
$expected = (($version -split '\.') + '0', '0', '0')[0..3] -join '.'
if ($built.FileVersion -ne $expected -or $built.ProductName -ne 'ScreenShotX') {
    throw "The built program says '$($built.ProductName)' $($built.FileVersion), expected ScreenShotX $expected."
}

# Exactly these two files, at the top of the archive.
Copy-Item $exe, (Join-Path $root 'LICENSE') $stage
Compress-Archive -Path (Join-Path $stage 'ScreenShotX.exe'), (Join-Path $stage 'LICENSE') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"Package: $zip"
"Size:    $((Get-Item $zip).Length) bytes"
"SHA-256: $hash"
