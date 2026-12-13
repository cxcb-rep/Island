param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]{0,47}$')][string]$Id,
    [Parameter(Mandatory)][ValidateLength(1,60)][string]$Name,
    [Parameter(Mandatory)][ValidateSet('running','done','error','cancelled')][string]$State,
    [DateTimeOffset]$StartedAt = [DateTimeOffset]::MinValue,
    [string]$Folder = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'IslandDesktop\agents')
)
$ErrorActionPreference = 'Stop'
$now = [DateTimeOffset]::UtcNow
$Folder = [IO.Path]::GetFullPath($Folder)
[IO.Directory]::CreateDirectory($Folder) | Out-Null
$path = Join-Path $Folder "$Id.json"
if (!$PSBoundParameters.ContainsKey('StartedAt')) {
    if (Test-Path -LiteralPath $path) {
        $previous = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($previous.state -eq 'running') { $StartedAt = [DateTimeOffset]$previous.startedAt }
    }
    if ($StartedAt -eq [DateTimeOffset]::MinValue) { $StartedAt = $now }
}
$temp = Join-Path $Folder ("$Id-" + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    $payload = @{
        name = $Name
        state = $State.ToLowerInvariant()
        startedAt = $StartedAt.UtcDateTime.ToString('o')
        updatedAt = $now.UtcDateTime.ToString('o')
    } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText($temp, $payload, [Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, "$temp.bak") }
    else { [IO.File]::Move($temp, $path) }
}
finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }; if ([IO.File]::Exists("$temp.bak")) { [IO.File]::Delete("$temp.bak") } }
