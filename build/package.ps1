<#
.SYNOPSIS
    Builds Saraj, and the Saraj.Bench latency test, as self-contained zips for 64-bit Windows 11: no .NET install
    is needed on the target PC.

.DESCRIPTION
    Publishes each app for win-x64 with the .NET runtime inside one exe (WPF's few native libraries stay beside
    it), adds the README and the third-party notices, zips each folder, and writes each zip's SHA-256 to a text file
    beside it (NAME-sha256.txt, so it reads clearly when Windows hides file extensions). Output goes to artifacts\
    (ignored by git). Nothing is signed, so Windows SmartScreen may warn the first time it runs.

    The exe isn't compressed: compression would halve the unpacked folder but double the memory Saraj uses while
    it runs (measured: about 330 MB against 170 MB), and the zip is about the same size either way.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\package.ps1
#>
param(
    [string]$Runtime = 'win-x64',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
$artifacts = Join-Path $root 'artifacts'

$common = @('-c', $Configuration, '-r', $Runtime, '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:DebugType=None', '-p:DebugSymbols=false', '-p:SatelliteResourceLanguages=en')

function Publish-Zip([string]$app, [string]$project) {
    $name = "$app-$version-$Runtime"
    $out = Join-Path $artifacts $name
    $zip = "$out.zip"
    $sums = Join-Path $artifacts "$name-sha256.txt"
    foreach ($old in $out, $zip, $sums) {
        if (Test-Path $old) { Remove-Item -Recurse -Force $old }
    }

    Write-Host "Publishing $app $version for $Runtime..."
    dotnet publish (Join-Path $root $project) @common -o $out
    if ($LASTEXITCODE -ne 0) { throw "Publishing $app failed." }

    Copy-Item (Join-Path $root 'README.md') $out
    Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $out
    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -Path $sums -Value "$hash  $name.zip" -Encoding ascii

    $size = (Get-Item $zip).Length / 1MB
    $unpacked = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
    Write-Host ("{0}: {1:0.0} MB, {2:0} MB unpacked, SHA-256 {3}" -f (Split-Path -Leaf $zip), $size, $unpacked, $hash)
}

Publish-Zip 'Saraj' 'src\Saraj.App\Saraj.App.csproj'
Publish-Zip 'Saraj.Bench' 'tools\Saraj.Bench\Saraj.Bench.csproj'
Write-Host "Done. The zips are in $artifacts."
