<#
  Token usage per request, read from Claude Code's session transcript (read-only).

  Claude Code writes every reply to a .jsonl transcript with its API usage. This script groups the
  replies by the message you sent and sums them:
    input        = new (uncached) input tokens
    cache write  = tokens written to the prompt cache
    cache read   = tokens read back from the prompt cache (much cheaper than input)
    output       = tokens Claude wrote (text, code, tool calls)

  Usage:
    powershell -ExecutionPolicy Bypass -File tools-src\token-usage.ps1            # table for every request
    powershell -ExecutionPolicy Bypass -File tools-src\token-usage.ps1 -Last 1    # only the latest request
    powershell -ExecutionPolicy Bypass -File tools-src\token-usage.ps1 -Markdown  # rows for WORK-LOG.md
    ... -Transcript <path.jsonl>                                                   # a specific session
#>
param(
    [string]$Transcript = "",
    [int]$Last = 0,
    [switch]$Markdown
)

$ErrorActionPreference = "Stop"
if (-not $Transcript) {
    $root = Split-Path $PSScriptRoot -Parent
    # Claude Code names the folder after the project path: "d:\Personal work\x" -> "d--Personal-work-x".
    $slug = ($root -replace '[:\\/ ]', '-')
    $dir = Get-ChildItem (Join-Path $env:USERPROFILE ".claude\projects") -Directory |
        Where-Object { $_.Name -ieq $slug } | Select-Object -First 1
    if (-not $dir) { throw "No Claude Code transcripts found for $root" }
    $Transcript = (Get-ChildItem $dir.FullName -Filter *.jsonl | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}

$turns = New-Object System.Collections.ArrayList
$current = $null
$seen = @{}

foreach ($line in [System.IO.File]::ReadLines($Transcript)) {
    # Cheap filter before parsing: only user prompts and assistant replies matter.
    if ($line -notmatch '"type":"(user|assistant)"') { continue }
    try { $o = $line | ConvertFrom-Json } catch { continue }

    if ($o.type -eq "user" -and -not $o.isMeta -and -not $o.isSidechain) {
        $c = $o.message.content
        $text = $null
        if ($c -is [string]) { $text = $c }
        elseif ($c) {
            $hasToolResult = @($c | Where-Object { $_.type -eq "tool_result" }).Count -gt 0
            if (-not $hasToolResult) { $text = (@($c | Where-Object { $_.type -eq "text" } | ForEach-Object { $_.text }) -join " ") }
        }
        if ($text -and $text.Trim() -and $text -notmatch '^\s*<(command-|local-command|system-reminder)') {
            if ($text -match '^This session is being continued') { $text = "(conversation summary after the context was compacted)" }
            $preview = (($text -replace '<[^>]+>', ' ') -replace '\s+', ' ').Trim()
            if ($preview.Length -gt 70) { $preview = $preview.Substring(0, 70) + "..." }
            $current = [pscustomobject]@{ N = $turns.Count + 1; Time = $o.timestamp; Request = $preview
                                          Input = 0; CacheWrite = 0; CacheRead = 0; Output = 0; Replies = 0 }
            [void]$turns.Add($current)
        }
        continue
    }

    if ($o.type -eq "assistant" -and $o.message.usage -and $current) {
        # A reply can be written in several lines with the same id; count each id once (its last usage).
        $id = $o.message.id
        $u = $o.message.usage
        if ($id -and $seen.ContainsKey($id)) {
            $prev = $seen[$id]
            $current.Input -= $prev.input_tokens; $current.CacheWrite -= $prev.cache_creation_input_tokens
            $current.CacheRead -= $prev.cache_read_input_tokens; $current.Output -= $prev.output_tokens
            $current.Replies--
        }
        if ($id) { $seen[$id] = $u }
        $current.Input += [long]$u.input_tokens
        $current.CacheWrite += [long]$u.cache_creation_input_tokens
        $current.CacheRead += [long]$u.cache_read_input_tokens
        $current.Output += [long]$u.output_tokens
        $current.Replies++
    }
}

$rows = $turns | ForEach-Object {
    $_ | Add-Member -NotePropertyName Total -NotePropertyValue ($_.Input + $_.CacheWrite + $_.CacheRead + $_.Output) -PassThru
}
if ($Last -gt 0) { $rows = $rows | Select-Object -Last $Last }

function F([long]$n) { $n.ToString("N0", [Globalization.CultureInfo]::InvariantCulture) }

if ($Markdown) {
    "| # | Request | Model calls | Input | Cache write | Cache read | Output | Total |"
    "|---|---------|------------:|------:|------------:|-----------:|-------:|------:|"
    foreach ($r in $rows) {
        "| $($r.N) | $($r.Request -replace '\|', '/') | $($r.Replies) | $(F $r.Input) | $(F $r.CacheWrite) | $(F $r.CacheRead) | $(F $r.Output) | $(F $r.Total) |"
    }
    $all = $turns
    "| | **Session total** | $(($all | Measure-Object Replies -Sum).Sum) | $(F ($all | Measure-Object Input -Sum).Sum) | $(F ($all | Measure-Object CacheWrite -Sum).Sum) | $(F ($all | Measure-Object CacheRead -Sum).Sum) | $(F ($all | Measure-Object Output -Sum).Sum) | $(F ($all | ForEach-Object { $_.Input + $_.CacheWrite + $_.CacheRead + $_.Output } | Measure-Object -Sum).Sum) |"
}
else {
    $rows | Format-Table N, Request, Replies, Input, CacheWrite, CacheRead, Output, Total -AutoSize | Out-String -Width 220
}
