$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
    $metadata = Get-ChildItem -LiteralPath $sdk -Directory |
        Where-Object { $_.Name -match '^10\.0\.\d+\.0$' -and (Test-Path (Join-Path $_.FullName 'Windows.winmd')) } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$metadata) { throw 'Install Windows SDK 10.0.26100.0 or later.' }
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    $writer = [System.Resources.ResourceWriter]::new((Join-Path $PSScriptRoot 'bin\Island.g.resources'))
    try {
        foreach ($file in 'Inter-Regular.ttf','Inter-SemiBold.ttf','LICENSE.txt') {
            $inputFile = Join-Path $PSScriptRoot "assets\fonts\$file"
            $writer.AddResource('fonts/' + $file.ToLowerInvariant(), [IO.File]::OpenRead($inputFile), $true)
        }
    } finally { $writer.Close() }
    $refs = @('WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes') |
        ForEach-Object { "/r:$framework\WPF\$_.dll" }
    $refs += "/r:$($metadata.FullName)\Windows.winmd"
    & "$framework\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:bin\Island.exe `
        /resource:src\Settings.xaml,Settings.xaml /resource:bin\Island.g.resources,Island.g.resources `
        /resource:assets\Island.ico,Island.ico /win32icon:assets\Island.ico /r:System.Runtime.WindowsRuntime.dll /r:System.Runtime.dll `
        /r:System.Runtime.Serialization.dll /r:System.Xml.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll $refs src\Island.cs src\AgentFeed.cs src\CustomWidget.cs src\OutputSpectrum.cs `
        src\DropIsland.cs src\DropShelf.cs src\DropThumbnails.cs src\DropDrawing.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    Get-FileHash -LiteralPath bin\Island.exe -Algorithm SHA256
} finally { Pop-Location }
