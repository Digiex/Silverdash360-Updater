<#
.SYNOPSIS
Builds the plugin and writes its package, dist\Silverdash360-Update-<version>.zip, with a .sha256 file beside it.

.DESCRIPTION
Three steps:

  1. ref\Silverdash360.dll, the assembly the plugin is compiled against, is taken from Silverdash360 1.1.0's console
     zip (-Silverdash): the plugin runs inside that version and calls its updater.
  2. Assets\updater.xex is built in WSL from the Xbox 360 ADK's native\updater (-Adk, -Xsdk), unless -SkipNative says
     to take the one that's there.
  3. The plugin is built, and bin\Release\Plugins\silverdash-updater is zipped, its names written with /.

The version is plugin.json's, which silverdash-app.json must repeat.

.EXAMPLE
.\build.ps1 -Silverdash ..\Silverdash360\dist\Silverdash360-Xbox360-1.1.0.zip
#>
param(
    [Parameter(Mandatory)][string]$Silverdash,
    [string]$Adk = (Join-Path $PSScriptRoot '..\Xbox360ADK'),
    # An xsdk checkout in WSL, built, whose rename and unlink take files open elsewhere.
    [string]$Xsdk = '$HOME/xsdk-adk',
    [string]$Distro = 'Ubuntu-24.04',
    [switch]$SkipNative
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$version = (Get-Content (Join-Path $PSScriptRoot 'plugin.json') -Raw | ConvertFrom-Json).version
$manifest = Get-Content (Join-Path $PSScriptRoot 'silverdash-app.json') -Raw | ConvertFrom-Json
$name = "Silverdash360-Update-$version.zip"
if ($manifest.version -ne $version -or $manifest.package -ne $name) {
    throw "silverdash-app.json has version $($manifest.version) and package $($manifest.package): plugin.json's version is $version, so $name"
}

# 1. The reference assembly.
$ref = Join-Path $PSScriptRoot 'ref'
New-Item -ItemType Directory -Force $ref | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Silverdash).Path)
try {
    $entry = $zip.GetEntry('Silverdash360.dll')
    if (-not $entry) { throw "$Silverdash has no Silverdash360.dll at its root: give Silverdash360 1.1.0's console zip" }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $ref 'Silverdash360.dll'), $true)
} finally { $zip.Dispose() }

# 2. updater.xex.
$assets = Join-Path $PSScriptRoot 'Assets'
if (-not $SkipNative) {
    $native = (Resolve-Path (Join-Path $Adk 'native\updater')).Path
    $wslNative = '/mnt/' + $native.Substring(0, 1).ToLower() + $native.Substring(2).Replace('\', '/')
    wsl -d $Distro -- bash -lc "make -s -C '$wslNative' XSDK=$Xsdk OUT=`$HOME/build/adk-updater && cp `$HOME/build/adk-updater/updater.xex '$wslNative/updater.xex.built'"
    if ($LASTEXITCODE -ne 0) { throw 'updater.xex was not built' }
    Move-Item -Force (Join-Path $native 'updater.xex.built') (Join-Path $assets 'updater.xex')
}
if (-not (Test-Path (Join-Path $assets 'updater.xex'))) { throw 'Assets\updater.xex is missing: build without -SkipNative' }

# 3. The plugin and its package.
$layout = Join-Path $PSScriptRoot 'src\bin\Release\Plugins\silverdash-updater'
if (Test-Path $layout) { Remove-Item -Recurse -Force $layout }
dotnet build -c Release (Join-Path $PSScriptRoot 'src\Updater.csproj') --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'the plugin was not built' }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$package = Join-Path $dist $name
if (Test-Path $package) { Remove-Item $package }
$out = [IO.Compression.ZipFile]::Open($package, 'Create')
try {
    foreach ($file in Get-ChildItem $layout -Recurse -File | Sort-Object FullName) {
        $inside = $file.FullName.Substring($layout.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($out, $file.FullName, $inside, 'Optimal') | Out-Null
    }
} finally { $out.Dispose() }
$hash = (Get-FileHash $package -Algorithm SHA256).Hash.ToLower()
Set-Content -Path "$package.sha256" -Value "$hash  $name" -NoNewline
Copy-Item (Join-Path $PSScriptRoot 'icon.png'), (Join-Path $PSScriptRoot 'silverdash-app.json') $dist
"$package ($([math]::Round((Get-Item $package).Length / 1KB)) KB)"
"A release carries it with dist\icon.png and dist\silverdash-app.json."
