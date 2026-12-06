$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    & .\outputs\source\build.ps1
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
        $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
    }
    $libraries = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xaml.dll',
        'System.Xml.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll')
    $references = foreach ($library in $libraries) { '/reference:' + (Join-Path $framework $library) }
    & (Join-Path $framework 'csc.exe') /nologo /noconfig /nostdlib+ /target:exe /codepage:65001 `
        /win32manifest:outputs\source\app.manifest /out:work\ViewerChecks.exe @references `
        work\ViewerChecks.cs work\PickingChecks.cs
    if ($LASTEXITCODE -ne 0) { throw "Test build failed ($LASTEXITCODE)" }
    & .\work\ViewerChecks.exe
    if ($LASTEXITCODE -ne 0) { throw "Viewer checks failed ($LASTEXITCODE)" }
} finally {
    Pop-Location
}
