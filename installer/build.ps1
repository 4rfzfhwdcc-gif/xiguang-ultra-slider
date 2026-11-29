$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$scratch = Join-Path $PSScriptRoot '.out'
$version = (Get-Content -LiteralPath (Join-Path $root 'package.json') -Raw | ConvertFrom-Json).version
$archive = Join-Path $dist "xiguang-ultra-slider-$version.tgz"
$setup = Join-Path $dist 'Xiguang-Ultra-Slider-Setup.exe'
$csc = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe')
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (!$csc) { throw 'Install .NET Framework 4.x to build the Windows installer.' }

function Assert-Success([string] $operation) {
    if ($LASTEXITCODE -ne 0) { throw "$operation failed ($LASTEXITCODE)." }
}

New-Item -ItemType Directory -Path $dist,$scratch -Force | Out-Null
$staging = Join-Path $scratch ([Guid]::NewGuid().ToString('N'))
$payloadFiles = Join-Path $staging 'payload'
New-Item -ItemType Directory -Path $payloadFiles | Out-Null
$zip = Join-Path $staging 'payload.zip'

& node --check (Join-Path $root 'index.js')
Assert-Success 'Host syntax check'
& node --check (Join-Path $root 'client.js')
Assert-Success 'Browser syntax check'
& npm.cmd pack $root --pack-destination $dist --ignore-scripts
Assert-Success 'Plugin pack'
& tar.exe -xzf $archive --strip-components 1 -C $payloadFiles
Assert-Success 'Plugin unpack'

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($payloadFiles, $zip)
$stagedSetup = Join-Path $staging 'Setup.exe'
$compilerArgs = @('/nologo', '/utf8output', '/target:winexe', '/platform:anycpu', '/optimize+',
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll', "/resource:$zip,payload.zip",
    "/resource:$archive,plugin.tgz", "/out:$stagedSetup", (Join-Path $PSScriptRoot 'Installer.cs'))
& $csc @compilerArgs
Assert-Success 'Installer compilation'
$test = Start-Process -FilePath $stagedSetup -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if ($test.ExitCode -ne 0) { throw "Installer self-test failed ($($test.ExitCode))." }
Copy-Item -LiteralPath $stagedSetup -Destination $setup -Force

$checksums = foreach ($path in @($setup, $archive)) {
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($path))"
}
$checksums | Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Write-Output "Build and installer self-test passed. Artifacts: $dist"
