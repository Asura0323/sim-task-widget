# Build SimTaskWidget with the in-box .NET Framework compiler (offline, no NuGet).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw 'csc.exe from .NET Framework 4.x not found' }

$outDir = Join-Path $root 'dist\SimTaskWidget'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
# The dist folder doubles as the run directory: keep reports/ and diagnostics/.
foreach ($name in @('SimTaskWidget.exe', 'SimTaskWidgetTests.exe', 'REVIEW-REQUEST.md')) {
    $stale = Join-Path $outDir $name
    if (Test-Path $stale) { Remove-Item $stale -Force -ErrorAction SilentlyContinue }
}

$src = @(Get-ChildItem (Join-Path $root 'src') -Recurse -Filter *.cs | ForEach-Object { $_.FullName })
$refs = @(
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:System.Management.dll', '/r:System.Web.Extensions.dll'
)
$common = @('/nologo', '/optimize+', '/platform:anycpu') + $refs

Write-Host 'Compiling SimTaskWidget.exe ...'
& $csc @common '/target:winexe' ('/win32manifest:' + (Join-Path $root 'src\app.manifest')) `
    ('/out:' + (Join-Path $outDir 'SimTaskWidget.exe')) @src
if ($LASTEXITCODE -ne 0) { throw "App compile failed ($LASTEXITCODE)" }

Write-Host 'Compiling SimTaskWidgetTests.exe ...'
$testSrc = @($src | Where-Object { $_ -notlike '*\Program.cs' })
$testSrc += (Join-Path $root 'tests\TestMain.cs')
& $csc @common '/target:exe' ('/out:' + (Join-Path $outDir 'SimTaskWidgetTests.exe')) @testSrc
if ($LASTEXITCODE -ne 0) { throw "Test compile failed ($LASTEXITCODE)" }

$files = @(
    @{ From = 'rules\identify.json'; To = 'rules\identify.json' },
    @{ From = 'start-widget.cmd'; To = 'start-widget.cmd' },
    @{ From = 'collect-diagnose.cmd'; To = 'collect-diagnose.cmd' }
)
foreach ($f in $files) {
    $from = Join-Path $root $f.From
    if (Test-Path $from) {
        $to = Join-Path $outDir $f.To
        $dir = Split-Path -Parent $to
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
        Copy-Item $from $to -Force
    }
}
$docFiles = @('README.md', 'README.zh-CN.md', 'VERSION-COVERAGE.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', 'LICENSE')
foreach ($doc in $docFiles) {
    $from = Join-Path $root $doc
    if (Test-Path $from) { Copy-Item $from $outDir -Force }
}
Get-ChildItem $root -Filter *.json -File | Copy-Item -Destination $outDir -Force
$docs = Join-Path $root 'docs'
if (Test-Path $docs) {
    $target = Join-Path $outDir 'docs'
    if (-not (Test-Path $target)) { New-Item -ItemType Directory -Path $target | Out-Null }
    Copy-Item (Join-Path $docs '*') $target -Force
}
$samples = Join-Path $root 'samples'
if (Test-Path $samples) {
    $target = Join-Path $outDir 'samples'
    if (-not (Test-Path $target)) { New-Item -ItemType Directory -Path $target | Out-Null }
    Copy-Item (Join-Path $samples '*') $target -Force
}
Write-Host ("Done: {0}" -f $outDir)
