# VideoDesk for Windows and Android

![VideoDesk on Windows and Android](docs/banner.png)

A small app that downloads YouTube videos, audio, transcripts, subtitles and thumbnails, up to 4K/8K, and lets you
study any video or channel like a creator: views, engagement, outliers, tags, transcripts. No ads, no analytics, no
servers. It drives [yt-dlp](https://github.com/yt-dlp/yt-dlp) and ffmpeg locally, on a Windows PC or an Android phone.

> [!NOTE]
> **This is a fun side project, made for testing and learning.** It isn't a commercial product, isn't affiliated
> with YouTube or Google, and comes with no warranty or support. Only download videos you own or have permission to use.

## Download

Every file is on the **[latest release](https://github.com/namishkashyap/VideoDesk/releases/latest)** page. Pick the
one for your device:

| Platform | Download | Size | Needs |
|----------|----------|------|-------|
| **Windows** | [**VideoDesk-Setup-1.1.0.exe**](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-Setup-1.1.0.exe) | 76 MB | Windows 10 or 11, 64-bit |
| **Android** (most phones) | [**VideoDesk-1.1.0-arm64-v8a.apk**](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-1.1.0-arm64-v8a.apk) | 54 MB | Android 8.0 or newer, 64-bit |
| Android, older 32-bit phones | [VideoDesk-1.1.0-armeabi-v7a.apk](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-1.1.0-armeabi-v7a.apk) | 47 MB | Android 8.0 or newer |
| Android, not sure which | [VideoDesk-1.1.0-universal.apk](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-1.1.0-universal.apk) | 192 MB | Any Android 8.0+ device |
| Android emulator, x86 tablets | [x86_64](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-1.1.0-x86_64.apk) · [x86](https://github.com/namishkashyap/VideoDesk/releases/latest/download/VideoDesk-1.1.0-x86.apk) | 56 MB / 52 MB | Android 8.0 or newer |
| **macOS** | Not available yet | | There's no Mac version yet. |

### Install on Windows

1. Download **VideoDesk-Setup-1.1.0.exe** and run it. No admin rights needed.
2. Windows may say *"Windows protected your PC"*, because Setup isn't code-signed. Click **More info → Run anyway**.
3. Click **Install**, then start VideoDesk from the Start menu.

The first start downloads ffmpeg and deno into the app's folder if the PC doesn't already have them (about 135 MB).
More details are in [Install it on any PC](#install-it-on-any-pc).

### Install on Android

1. Open this page on the phone and tap the **arm64-v8a** APK. If it says the app isn't compatible, use the
   **universal** one.
2. Open the downloaded file. When asked, allow your browser or file manager to **Install unknown apps**.
3. Tap **Install**. If Play Protect warns that the app is unknown, tap **More details → Install anyway**.

The first start unpacks the download engine, which takes about half a minute. To get a link into the app, use
**Share → VideoDesk** in the YouTube app, or paste it on the Home page.

### macOS

There's no Mac version yet. The Windows app is built with WPF, which only runs on Windows.

## Screenshots

| Windows: Home | Windows: Advanced features |
|---|---|
| ![Windows home page](docs/screenshots/windows-home.png) | ![Windows Advanced features page](docs/screenshots/windows-advanced.png) |

| Android: Home | Android: Advanced |
|---|---|
| <img src="docs/screenshots/android-home.png" width="300" alt="Android home page"> | <img src="docs/screenshots/android-advanced.png" width="300" alt="Android Advanced page"> |

## Get the source code

```bash
git clone https://github.com/namishkashyap/VideoDesk.git
cd VideoDesk
```

Or click **Code → Download ZIP** at the top of the repository page. To build the apps yourself, see
[Building from source](#building-from-source) (Windows) and [Android](#android) (APKs).

## Android

Install **`dist\android\VideoDesk-1.1.0-arm64-v8a.apk`** on almost any phone from the last eight years
(64-bit ARM). There are also APKs for `armeabi-v7a` (older 32-bit phones), `x86_64`/`x86` (emulators,
some tablets) and a `universal` one (any device, 192 MB). Android 8.0 or newer.

- **Home:** the same design as Windows: paste a link (or share it from the YouTube app to VideoDesk), **Analyze video**,
  pick **Video / Audio / Transcript**, quality, **Download**. Playlists list every video with checkboxes.
- **Advanced:** the YouTube player stays at the top while you scroll. **Transcript** has tappable timestamps,
  **Follow playback**, search, every caption language, copy, share and export (TXT/SRT/VTT/JSON). **Subtitles**
  saves any track as SRT or VTT. **Metadata** shows views, engagement, the most-replayed graph, tags, chapters and
  the description. A playlist or channel link lists its videos; tap one to open it.
- **Downloads:** progress, cancel, retry. Progress also shows as a notification, and downloads continue in the background.
- **History, Settings:** open, share or delete past downloads; **Update yt-dlp** (stable or nightly), default format and quality, theme.
- Files go to **Downloads/VideoDesk** (`Video`, `Audio`, `Transcripts`, `Subtitles`, `Thumbnails`). No storage permission is needed on Android 10+.
- On first start the app unpacks its download engine (Python, ffmpeg and QuickJS for YouTube's JavaScript checks,
  from [youtubedl-android](https://github.com/yausername/youtubedl-android)) and updates yt-dlp to the latest
  version. It then checks for a newer yt-dlp once a day.

**Install from the PC:** turn on **Developer options → USB debugging** on the phone, connect it by USB, allow this PC, then run
`powershell -ExecutionPolicy Bypass -File .\build-android.ps1 -Install`. Or copy the APK to the phone and open it
(allow "Install unknown apps" for your file manager when asked).

**Build:** `powershell -ExecutionPolicy Bypass -File .\build-android.ps1` downloads a JDK, the Android SDK and Gradle into
`.build\android` the first time (nothing goes to C:), then writes signed APKs to `dist\android`. The release key is
created once in `android\keystore` and is **not** in git. Back it up, because updates to an installed app must be signed
with the same key. `-Debug` builds an unminified debug APK. `tools-src\android-emulator.ps1` starts a test emulator
(Android 15) and installs the x86_64 APK.

## Install it on any PC

Run **`dist\VideoDesk-Setup-1.1.0.exe`** (about 76 MB). You can copy it to another PC or share it.

- Installs for the current user into `%LOCALAPPDATA%\Programs\VideoDesk`. No admin rights needed.
  **Browse…** picks another folder; Setup always uses a `VideoDesk` folder inside the one you choose.
- Adds a Start menu shortcut and, optionally, a desktop shortcut.
- Adds VideoDesk to **Windows Settings → Apps**, which is also where you uninstall it.
- The target PC doesn't need .NET: the app inside is self-contained. Setup itself runs on the
  .NET Framework 4.8 that ships with Windows 10 and 11.
- If the PC has no ffmpeg or deno, VideoDesk downloads them into its `tools` folder the first time it
  starts (about 90 MB and 45 MB, from GitHub). **Settings → Tools** has buttons to retry.
- An installed copy saves downloads to **`Downloads\VideoDesk`** (change it in Settings).
- Running a newer Setup over an existing install updates it and keeps settings, history and tools.
- Uninstalling removes the program, its settings and history, the shortcuts and the Apps entry.
  Downloaded files are kept.

Setup isn't code-signed, so Windows SmartScreen may say *"Windows protected your PC"*. Click
**More info → Run anyway**.

Silent install, for scripts: `VideoDesk-Setup-1.1.0.exe /S [/D=<folder>] [/NoShortcuts] [/NoRegister] [/Log=<file>]`
(exit code 0 means success). Silent uninstall: `"<install folder>\VideoDesk.exe" --uninstall --quiet`.

## Run it without installing (portable)

Double-click **`app\VideoDesk.exe`**. The portable copy keeps everything, downloads included, inside `app\`.

You can also start it with a link, which fills in and fetches automatically:

```
app\VideoDesk.exe https://youtu.be/dQw4w9WgXcQ
```

## What it does

The design follows the mockups in `UI\` (homepage.png and advanced-section.png): a light indigo theme by
default when Windows is in light mode, and a matching dark theme (Settings → Appearance picks System, Light or Dark).

| Page | Features |
|------|----------|
| **Downloader** (home) | "Download from YouTube": paste a link (or **Paste**), then **Analyze video** or press Enter. Shows "Video analyzed", the title, channel, length and best quality, and **View video details**. Pick **Video**, **Audio** or **Transcript**, then the quality, audio format or caption language, and **Download**. The line under the button estimates the size ("MP4 · About 148 MB"). **More options** has subtitles, embed thumbnail/metadata, and the transcript file type (TXT with or without timestamps, SRT, VTT, JSON). Transcripts are saved to `<download folder>\Transcripts`. Playlists list every video with checkboxes and **Select all**. |
| Video quality | Best, 4K (2160p), 1440p, 1080p, 720p, 480p, 360p; only the qualities the video actually has are listed. Video and audio are merged by ffmpeg, H.264/AAC preferred at equal resolution. Quality caps use the shorter side, so a vertical Short at 1080p is 1080×1920. File names include the resolution, so two qualities of one video don't overwrite each other. Audio: MP3 192 kbps or M4A. |
| **Advanced features** | The link bar shows "Video ready" with **Change video**. Left: the **YouTube player** (plays inside the app), title, channel, length / quality / language chips, "About this video" and **Open on YouTube**. Right, three tabs. **Transcript**: every line with its timestamp; click one to jump the player there; **Follow playback** highlights and scrolls to the line being spoken; search; any caption language including auto-translations; **Copy text** and **Export transcript** as TXT (with or without timestamps), SRT, VTT or JSON. **Subtitles**: every caption track (creator, auto-generated, auto-translated) with a **Save** button for .srt or .vtt. **Metadata**: views, likes, comments, views per day, engagement, like rate, views ÷ subscribers, the **most-replayed graph**, best quality and codecs, category, language, captions, tags, hashtags, chapters, the full description with its links, top 100 comments on request, and **Save report** (Markdown plus yt-dlp's JSON). |
| Channel / playlist analysis | On the Advanced page, paste a **channel** (`@handle` works) or playlist link for: subscribers, median/average/total views, uploads in the last 30 and 90 days, posting gap, average length, the words that repeat in the best performers' titles, and a sortable table of every video with an **outlier score** (views ÷ the channel's median), views/day, approximate date, length and title length. Pick the Videos, Shorts or Live tab and how many videos. Double-click a row to open that video, select rows to download them, or **Export CSV**. Reports go to `<download folder>\Study`. |
| **Downloads** (top bar) | Active, completed and failed downloads with percentage, speed, ETA, **Cancel**, **Retry**, filter. The top-bar button shows how many are running; progress also shows on the taskbar button and in the window title. |
| History  | Everything you've downloaded, with thumbnail, type, size and date. Double-click opens the file. Right-click for share (copies the file to paste anywhere), copy link, show in folder, delete. |
| Settings | **Update yt-dlp** (shows the version before and after; stable or nightly), download folder, default format, quality and options, downloads at the same time, theme (System, Light or Dark), tool status, app and yt-dlp versions. |

Files are downloaded into a temp folder first. Only the finished file is moved to
`Downloads\Video` or `Downloads\Audio`.

## Folder layout

The portable copy keeps everything inside this folder and writes nothing to your user profile on C:.
An installed copy keeps the same layout inside its install folder, except that downloads go to `Downloads\VideoDesk`.

```
Youtube Downloader Tool\
├── dist\
│   └── VideoDesk-Setup-1.1.0.exe  ← the installer
├── app\                  ← the portable program (needs the .NET 10 Desktop Runtime)
│   ├── VideoDesk.exe
│   ├── tools\yt-dlp.exe  ← the app's own yt-dlp, updated from Settings
│   ├── data\             ← settings.json, history.json, thumbnails, caches, temp, tubesaver.log
│   └── Downloads\        ← default save folder (Video\ and Audio\); change it in Settings
├── src\TubeSaver\        ← app source code (C#, WPF, .NET 10; the folder keeps its original name)
├── src\TubeSaver.Setup\  ← installer source code (C#, WinForms, .NET Framework 4.8)
├── android\              ← Android app source (Kotlin, Jetpack Compose)
├── build.ps1             ← builds src into app\ (and dist\ with -Installer)
├── build-android.ps1     ← builds the Android APKs into dist\android
├── docs\                 ← README banner and screenshots (tools-src\make-banner.ps1 rebuilds the banner)
├── tools-src\            ← dev helpers (icon generator, UI screenshot scripts)
└── .build\               ← build caches (safe to delete)
```

## 4K and codecs

YouTube serves H.264 only up to 1080p. Above that (1440p, 4K, 8K, HDR) it only offers **VP9** or **AV1**, so a 4K
download is VP9/AV1 video in an MP4. It plays in Windows Media Player, Films & TV and VLC. Some editors (older Premiere
Pro, many phones) need it converted to H.264 first. "Best" picks the highest resolution available, and at the same
resolution prefers H.264.

**Advanced features → Metadata → Details → Codecs** shows exactly what a video offers, for example
`VP9 up to 2160p · AV1 up to 2160p · H.264 up to 1080p`.

## Updating yt-dlp

YouTube changes often. When downloads start failing ("YouTube changed something…"):

1. Open **Settings → yt-dlp engine**.
2. Click **Update yt-dlp**. The result line shows `old version → new version`.
3. If it's still broken, switch **Update channel** to **Nightly** and update again. Fixes reach nightly first.

If `tools\yt-dlp.exe` is ever missing, the app downloads it again on start, or you can use **Install yt-dlp**.

## ffmpeg and deno

- **ffmpeg** merges video and audio and converts to MP3. Required.
- **deno** solves YouTube's JavaScript checks. Strongly recommended.

VideoDesk looks in its `tools\` folder first, then on your `PATH`. If neither has them, it downloads
them on first start: ffmpeg from [yt-dlp/FFmpeg-Builds](https://github.com/yt-dlp/FFmpeg-Builds) into
`tools\ffmpeg\`, and deno from [denoland/deno](https://github.com/denoland/deno/releases) into `tools\`.
On this PC both are already installed with winget, so nothing is downloaded.

## Blank window on laptops with two GPUs

Some laptops with Intel + NVIDIA graphics show WPF windows as a blank white or dark rectangle under GPU rendering.
VideoDesk therefore draws on the CPU by default, which is plenty for this UI. Start it with `--gpu` to use GPU
rendering instead.

## Building from source

Requires the .NET 10 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This publishes a single-file `app\VideoDesk.exe`. The script points the .NET CLI home, the NuGet caches
and TEMP at `.build\`, so building doesn't write to your profile either.

To also build the installer:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Installer
```

This publishes a self-contained VideoDesk into `.build\payload\`, zips it with `tools\yt-dlp.exe`,
embeds the zip in `VideoDesk-Setup.exe`, and writes `dist\VideoDesk-Setup-<version>.exe`. The version
comes from `<Version>` in `src\TubeSaver\TubeSaver.csproj`.

### Self-test (no UI)

Runs fetch, download and history through the same code the UI uses, and writes `app\data\selftest.log`:

```powershell
Start-Process app\VideoDesk.exe -ArgumentList '--selftest','https://www.youtube.com/watch?v=jNQXAC9IVRw' -Wait
# options: --audio (MP3) | --m4a | --quality 2160|1440|1080|720 | --subs | --fetch-only | --update-only
#          --install-tools (download ffmpeg/deno first if missing)
```

Study self-test (reads metadata only, nothing is downloaded unless `--save`):

```powershell
Start-Process app\VideoDesk.exe -ArgumentList '--selftest','https://youtu.be/LXb3EKWsInQ','--study','--comments','--save' -Wait
Start-Process app\VideoDesk.exe -ArgumentList '--selftest','@mkbhd','--study','--limit','100','--save' -Wait
# --shorts / --live pick the channel tab; --save writes the report, thumbnail, transcript or CSV
```

## Troubleshooting

| Message | What to do |
|---------|------------|
| "YouTube changed something…" / HTTP 403 | Settings → Update yt-dlp (try Nightly if needed). |
| "age-restricted" / "private" / "members only" | These need a signed-in account; VideoDesk doesn't use accounts. |
| "confirm this isn't a bot" / HTTP 429 | YouTube is rate-limiting you. Wait a while and retry. |
| "ffmpeg wasn't found" | Settings → Tools → **Install ffmpeg**, or put `ffmpeg.exe` in the `tools` folder. |
| "Windows protected your PC" when running Setup | Setup isn't code-signed. Click **More info → Run anyway**. |
| "Video can't be played here" in the player | The owner doesn't allow playback outside YouTube. Use **Open on YouTube**; the transcript, subtitles and metadata still work. |
| Metadata shows "subscriber count not shown" | The video is a collab. YouTube lists several creators and the count yt-dlp gets can belong to a co-creator. |
| Channel dates show "~Nov 2026" or "~2024" | Channel pages only say "3 weeks ago" or "2 years ago", so older dates are approximate. Open a single video for its exact date and time. |

Details of every yt-dlp run are logged in `app\data\tubesaver.log`.
