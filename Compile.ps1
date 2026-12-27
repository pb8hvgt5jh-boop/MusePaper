param([switch]$Test, [string]$Video)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Requires .NET Framework 4.x (x64) with WPF.' }
$src = Join-Path $PSScriptRoot 'src'
$bin = Join-Path $PSScriptRoot 'bin'
[void][System.IO.Directory]::CreateDirectory($bin)
$files = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | Sort-Object Name | Select-Object -ExpandProperty FullName)
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001',
    "/lib:$framework\WPF",
    '/reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll',
    "/resource:$src\Main.xaml,Main.xaml",
    "/win32icon:$src\MusePaper.ico",
    "/win32manifest:$src\Paper.manifest")
$product = 'MusePaper'
if ($Video) {
    $target = Join-Path $bin 'VideoMotion.exe'
    $flags += @('/target:exe','/main:MusePaper.VideoMotion')
    $files += (Join-Path $PSScriptRoot 'tests\VideoMotion.cs')
} elseif ($Test) {
    $target = Join-Path $bin 'Regression.exe'
    $flags += @('/target:exe','/main:MusePaper.Regression')
    $files += (Join-Path $PSScriptRoot 'tests\Regression.cs')
} else {
    $target = Join-Path $bin "$product.exe"
    $flags += '/target:winexe'
}
& $compiler @flags "/out:$target" @files
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if (!$Video -and !$Test -and (Test-Path -LiteralPath "$PSScriptRoot\examples")) {
    [void][System.IO.Directory]::CreateDirectory("$bin\examples")
    Get-ChildItem -LiteralPath "$PSScriptRoot\examples" -Filter '*.png' -File |
        Copy-Item -Destination "$bin\examples" -Force
}
Write-Output "Built $target"
if ($Video) {
    & $target (Resolve-Path -LiteralPath $Video).Path
    if ($LASTEXITCODE -ne 0) { throw 'Video motion check failed.' }
} elseif ($Test) {
    & $target
    if ($LASTEXITCODE -ne 0) { throw 'Regression failed.' }
}
