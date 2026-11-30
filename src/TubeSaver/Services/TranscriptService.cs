using System.Text.RegularExpressions;

namespace TubeSaver;

/// <summary>
/// Lists a video's caption tracks and fetches one as timed text through yt-dlp (YouTube's json3 format,
/// which unlike .vtt has no rolling duplicate lines in automatic captions).
/// </summary>
public sealed class TranscriptService
{
    private readonly YtDlpService _yt;

    public TranscriptService(YtDlpService yt) => _yt = yt;

    // ---------------------------------------------------------------- tracks

    /// <summary>Creator tracks first, then the automatic track in the spoken language, then machine translations.</summary>
    public static List<CaptionTrack> ParseTracks(JsonElement root)
    {
        var tracks = new List<CaptionTrack>();
        var language = root.TryGetProperty("language", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;

        if (root.TryGetProperty("subtitles", out var subs) && subs.ValueKind == JsonValueKind.Object)
            foreach (var p in subs.EnumerateObject())
            {
                if (p.Name.Equals("live_chat", StringComparison.OrdinalIgnoreCase)) continue;
                tracks.Add(new CaptionTrack(p.Name, TrackName(p.Value, p.Name), IsAuto: false, IsTranslation: false));
            }

        if (root.TryGetProperty("automatic_captions", out var auto) && auto.ValueKind == JsonValueKind.Object)
        {
            var props = auto.EnumerateObject().Select(p => (Name: p.Name, Value: p.Value)).ToList();
            // yt-dlp marks the track in the spoken language "<lang>-orig"; older data only has the language code.
            var originalIndex = props.FindIndex(p => p.Name.EndsWith("-orig", StringComparison.OrdinalIgnoreCase));
            if (originalIndex < 0 && language != null)
                originalIndex = props.FindIndex(p => p.Name.Equals(language, StringComparison.OrdinalIgnoreCase));
            string? originalName = null;
            if (originalIndex >= 0)
            {
                var (name, value) = props[originalIndex];
                originalName = name;
                tracks.Add(new CaptionTrack(name, CleanName(TrackName(value, name)), IsAuto: true, IsTranslation: false));
            }

            foreach (var p in props.Where(p => p.Name != originalName && !p.Name.EndsWith("-orig", StringComparison.OrdinalIgnoreCase))
                                   .OrderBy(p => TrackName(p.Value, p.Name), StringComparer.CurrentCultureIgnoreCase))
                tracks.Add(new CaptionTrack(p.Name, CleanName(TrackName(p.Value, p.Name)), IsAuto: true, IsTranslation: true));
        }
        return tracks;
    }

    /// <summary>The track to show first: the creator's in the video's language (or English), else the automatic one.</summary>
    public static CaptionTrack? DefaultTrack(IReadOnlyList<CaptionTrack> tracks, string? language)
    {
        bool Matches(CaptionTrack t, string? lang) => lang != null && (t.Lang.Equals(lang, StringComparison.OrdinalIgnoreCase) ||
                                                                       t.Lang.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase));
        return tracks.FirstOrDefault(t => !t.IsAuto && Matches(t, language))
            ?? tracks.FirstOrDefault(t => !t.IsAuto && Matches(t, "en"))
            ?? tracks.FirstOrDefault(t => t.IsAuto && !t.IsTranslation)
            ?? tracks.FirstOrDefault(t => !t.IsAuto)
            ?? tracks.FirstOrDefault();
    }

    private static string TrackName(JsonElement formats, string lang)
    {
        if (formats.ValueKind == JsonValueKind.Array)
            foreach (var f in formats.EnumerateArray())
                if (f.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } name)
                    return name;
        try { return CultureInfo.GetCultureInfo(lang.Replace("-orig", "")).EnglishName; }
        catch { return lang; }
    }

    private static string CleanName(string name) =>
        Regex.Replace(name, @"\s*\((auto-generated|Original|original)\)\s*$", "").Trim();

    public static string LanguageName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        try { return CultureInfo.GetCultureInfo(code).EnglishName; }
        catch { return code; }
    }

    // ---------------------------------------------------------------- fetching

    /// <summary>
    /// Downloads one caption track as timed cues. With <paramref name="infoJson"/> (the video's yt-dlp JSON)
    /// yt-dlp skips re-reading the video page, which makes this take a second or two.
    /// </summary>
    public async Task<List<TranscriptCue>> FetchCuesAsync(string url, CaptionTrack track, string? infoJson, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.TempDir, "subs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var args = _yt.CommonArgs();
            args.AddRange(new[]
            {
                "--skip-download", "--no-playlist", "--no-warnings",
                track.IsAuto ? "--write-auto-subs" : "--write-subs",
                "--sub-langs", Regex.Escape(track.Lang),
                "--sub-format", "json3/vtt/srt/best",
                "-o", Path.Combine(dir, "sub.%(ext)s"),
            });
            if (infoJson != null)
            {
                var info = Path.Combine(dir, "info.json");
                await File.WriteAllTextAsync(info, infoJson, ct).ConfigureAwait(false);
                args.Add("--load-info-json");
                args.Add(info);
            }
            else
            {
                args.Add("--");
                args.Add(url);
            }

            var r = await _yt.RunAsync(args, ct, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
            var file = Directory.EnumerateFiles(dir, "sub.*")
                .FirstOrDefault(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json3", StringComparison.OrdinalIgnoreCase));
            if (file == null)
                throw new YtDlpException(r.ExitCode != 0
                    ? ErrorMapper.Friendly(r.StdErr)
                    : "YouTube didn't return captions for this language.", r.StdErr);

            var text = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
            var cues = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".json3" => ParseJson3(text),
                ".srt" => ParseSrtOrVtt(text),
                _ => ParseSrtOrVtt(text),
            };
            if (cues.Count == 0) throw new YtDlpException("This caption track is empty.");
            return cues;
        }
        finally
        {
            ProcessUtil.TryDeleteDir(dir);
        }
    }

    public static List<TranscriptCue> ParseJson3(string json)
    {
        var cues = new List<TranscriptCue>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) return cues;
        foreach (var e in events.EnumerateArray())
        {
            if (!e.TryGetProperty("segs", out var segs) || segs.ValueKind != JsonValueKind.Array) continue;
            var sb = new StringBuilder();
            foreach (var s in segs.EnumerateArray())
                if (s.TryGetProperty("utf8", out var u) && u.ValueKind == JsonValueKind.String) sb.Append(u.GetString());
            var text = Clean(sb.ToString());
            if (text.Length == 0) continue;
            var start = e.TryGetProperty("tStartMs", out var ts) && ts.ValueKind == JsonValueKind.Number ? ts.GetDouble() / 1000 : 0;
            var dur = e.TryGetProperty("dDurationMs", out var dd) && dd.ValueKind == JsonValueKind.Number ? dd.GetDouble() / 1000 : 2;
            cues.Add(new TranscriptCue(start, start + dur, text));
        }
        // Automatic captions overlap (each line stays up until the next one ends); clip so cues don't overlap.
        for (int i = 0; i < cues.Count - 1; i++)
            if (cues[i].End > cues[i + 1].Start && cues[i + 1].Start > cues[i].Start)
                cues[i] = cues[i] with { End = cues[i + 1].Start };
        return cues;
    }

    private static readonly Regex TimeLine = new(@"(?:(\d+):)?(\d{1,2}):(\d{2})[.,](\d{3})\s*-->\s*(?:(\d+):)?(\d{1,2}):(\d{2})[.,](\d{3})", RegexOptions.Compiled);

    public static List<TranscriptCue> ParseSrtOrVtt(string text)
    {
        var cues = new List<TranscriptCue>();
        string? last = null;
        foreach (var block in Regex.Split(text.Replace("\r\n", "\n"), @"\n\s*\n"))
        {
            var lines = block.Split('\n');
            var timeIndex = Array.FindIndex(lines, l => TimeLine.IsMatch(l));
            if (timeIndex < 0) continue;
            var m = TimeLine.Match(lines[timeIndex]);
            double T(int g) => (m.Groups[g].Success ? int.Parse(m.Groups[g].Value) * 3600 : 0) + int.Parse(m.Groups[g + 1].Value) * 60 +
                               int.Parse(m.Groups[g + 2].Value) + int.Parse(m.Groups[g + 3].Value) / 1000.0;
            var body = Clean(string.Join(" ", lines.Skip(timeIndex + 1)));
            if (body.Length == 0 || body == last) continue; // .vtt automatic captions repeat the previous line
            last = body;
            cues.Add(new TranscriptCue(T(1), T(5), body));
        }
        return cues;
    }

    private static string Clean(string s)
    {
        s = Regex.Replace(s, "<[^>]+>", "");
        s = System.Net.WebUtility.HtmlDecode(s);
        return Regex.Replace(s.Replace('\n', ' '), @"\s+", " ").Trim();
    }

    /// <summary>Joins short cues into readable rows: about a sentence, at most ~8 seconds each.</summary>
    public static List<TranscriptSegment> Merge(IReadOnlyList<TranscriptCue> cues)
    {
        var result = new List<TranscriptSegment>();
        var sb = new StringBuilder();
        double start = 0, end = 0;
        void Flush()
        {
            if (sb.Length == 0) return;
            result.Add(new TranscriptSegment(result.Count, start, end, sb.ToString()));
            sb.Clear();
        }
        foreach (var c in cues)
        {
            if (sb.Length == 0) start = c.Start;
            else sb.Append(' ');
            sb.Append(c.Text);
            end = c.End;
            // A cue ending a sentence (or a sung line, or a [sound] tag) closes the row once it has some length.
            var sentenceEnd = ".?!…♪])\"".Contains(c.Text[^1]);
            if ((sentenceEnd && sb.Length >= 20) || sb.Length >= 100 || end - start >= 8) Flush();
        }
        Flush();
        return result;
    }
}
