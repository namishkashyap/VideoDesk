# Project rules for Claude

## Stay inside this folder

Write files only inside `D:\Personal work\Youtube Downloader Tool`. Never write to the C: drive (no memory files,
no scratchpad, no temp files there). Reading tools already installed on C: (ffmpeg, deno on PATH) is fine.

## Keep WORK-LOG.md up to date (every message)

For every message the user sends, add a numbered entry at the end of the entries in `WORK-LOG.md`, before the
"Token usage" section, in the same format as the existing entries:

```
## <n>. <short title>

**You asked:** <what the user asked, in plain words>

**Claude did:** <every change made: files, features, fixes, builds, tests; and anything not done or blocked>

**Tokens:** request #<row> in the table below.
```

- Write the entry before ending the turn, including for questions that needed no code change.
- Don't edit the area between the `TOKENS:START` and `TOKENS:END` markers. The Stop hook in
  `.claude\settings.json` runs `tools-src\update-token-log.ps1` after every reply and rewrites that table from
  the session transcript. To refresh it by hand: `powershell -ExecutionPolicy Bypass -File tools-src\update-token-log.ps1`.
- Token numbers come from `tools-src\token-usage.ps1` (real usage from the transcript). Never estimate them.

## Build

`powershell -ExecutionPolicy Bypass -File .\build.ps1` (app) or `.\build.ps1 -Installer` (also the installer). See README.md.
