$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $app = (Resolve-Path 'bin\Island.exe').Path
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $refs = @('WindowsBase','PresentationCore','PresentationFramework') |
        ForEach-Object { "/r:$framework\WPF\$_.dll" }
    $out = New-Item -ItemType Directory -Force -Path 'bin\tests'
    function Invoke-IslandTest([string]$name, [string[]]$sources, [string[]]$parameters) {
        $exe = Join-Path $out.FullName "$name.exe"
        & "$framework\csc.exe" /nologo /codepage:65001 /target:exe "/out:$exe" /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $refs $sources "tests\$name.cs"
        if ($LASTEXITCODE -ne 0) { throw "Failed to compile $name" }
        & $exe @parameters
        if ($LASTEXITCODE -ne 0) { throw "Failed $name" }
    }
    Invoke-IslandTest 'SpectrumTest' @('src\OutputSpectrum.cs')
    Invoke-IslandTest 'DropShelfTest' @('src\DropShelf.cs')
    $picture = Join-Path $out.FullName 'Sample (1).png'
    $document = Join-Path $out.FullName 'Test document.txt'
    Copy-Item docs\settings.png $picture
    Copy-Item LICENSE $document
    $hashes = (Get-FileHash $picture,$document).Hash
    Invoke-IslandTest 'DropIntegrationTest' @() @($app,$picture,$document)
    if (Compare-Object $hashes (Get-FileHash $picture,$document).Hash) { throw 'Original file changed.' }
    Write-Host 'PASS Original files unchanged'
} finally { Pop-Location }
