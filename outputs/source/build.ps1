$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$destination = Join-Path (Split-Path -Parent $PSScriptRoot) 'PixelLock.exe'
$libraries = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xaml.dll',
    'System.Xml.dll', 'System.Windows.Forms.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll')
$references = foreach ($library in $libraries) { '/reference:' + (Join-Path $framework $library) }
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName }
$options = @('/nologo', '/noconfig', '/nostdlib+', '/optimize+', '/target:winexe',
    '/platform:anycpu', '/codepage:65001', ('/out:' + $destination),
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')),
    ('/win32icon:' + (Join-Path $PSScriptRoot 'PixelLock.ico')),
    ('/resource:' + (Join-Path $PSScriptRoot 'MainWindow.xaml') + ',PixelLock.MainWindow.xaml'))
& (Join-Path $framework 'csc.exe') @options @references @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)" }
Write-Output $destination
