<#
  Refreshes the "Token usage" table in WORK-LOG.md from Claude Code's session transcript.

  Runs automatically as a Stop hook (.claude\settings.json) after every Claude reply; Claude Code
  passes the transcript path as JSON on stdin. Can also be run by hand:
      powershell -ExecutionPolicy Bypass -File tools-src\update-token-log.ps1
  Only the part of WORK-LOG.md between the two TOKENS markers is rewritten.
#>
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$log = Join-Path $root "WORK-LOG.md"
if (-not (Test-Path $log)) { exit 0 }

$transcript = ""
if ([Console]::IsInputRedirected) {
    try {
        $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
        if ($payload.transcript_path) { $transcript = $payload.transcript_path }
    } catch { }
}

$params = @{ Markdown = $true }
if ($transcript -and (Test-Path $transcript)) { $params.Transcript = $transcript }
$table = (& (Join-Path $PSScriptRoot "token-usage.ps1") @params) -join "`n"

$start = "<!-- TOKENS:START (updated automatically after every reply; do not edit by hand) -->"
$end = "<!-- TOKENS:END -->"
$text = [IO.File]::ReadAllText($log)
$i = $text.IndexOf($start)
$j = $text.IndexOf($end)
if ($i -lt 0 -or $j -lt $i) { exit 0 }

$stamp = "_Last updated: " + (Get-Date).ToString("yyyy-MM-dd HH:mm", [Globalization.CultureInfo]::InvariantCulture) + "_"
$new = $text.Substring(0, $i + $start.Length) + "`n" + $stamp + "`n`n" + $table + "`n" + $text.Substring($j)
[IO.File]::WriteAllText($log, $new, (New-Object Text.UTF8Encoding($false)))
