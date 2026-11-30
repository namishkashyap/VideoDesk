namespace TubeSaver;

/// <summary>One caption track YouTube offers for a video.</summary>
public sealed record CaptionTrack(string Lang, string Name, bool IsAuto, bool IsTranslation)
{
    /// <summary>"English", "English (auto-generated)", "French (auto-translated)".</summary>
    public string Label => Name + (IsAuto ? (IsTranslation ? " (auto-translated)" : " (auto-generated)") : "");

    public string KindLabel => !IsAuto ? "Creator" : IsTranslation ? "Auto-translated" : "Auto-generated";

    public override string ToString() => Label;
}

/// <summary>One timed line from a caption file.</summary>
public sealed record TranscriptCue(double Start, double End, string Text);

/// <summary>A readable transcript row (a few cues merged into a sentence or two).</summary>
public sealed class TranscriptSegment : ObservableObject
{
    public TranscriptSegment(int index, double start, double end, string text)
    {
        Index = index;
        Start = start;
        End = end;
        Text = text;
    }

    public int Index { get; }
    public double Start { get; }
    public double End { get; }
    public string Text { get; }
    public string StartText => TranscriptFormat.Clock(Start);

    private bool _isCurrent;
    /// <summary>The line being spoken in the player right now.</summary>
    public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }
}

public enum TranscriptExport { Txt, Srt, Vtt, Json }

public static class TranscriptFormat
{
    /// <summary>02:34 or 1:02:34.</summary>
    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    public static IReadOnlyList<Choice<TranscriptExport>> Choices { get; } = new[]
    {
        new Choice<TranscriptExport>(TranscriptExport.Txt, "TXT"),
        new Choice<TranscriptExport>(TranscriptExport.Srt, "SRT"),
        new Choice<TranscriptExport>(TranscriptExport.Vtt, "VTT"),
        new Choice<TranscriptExport>(TranscriptExport.Json, "JSON"),
    };

    public static string Extension(TranscriptExport f) => f switch
    {
        TranscriptExport.Srt => ".srt",
        TranscriptExport.Vtt => ".vtt",
        TranscriptExport.Json => ".json",
        _ => ".txt",
    };

    /// <summary>Plain text of the readable segments, optionally with [mm:ss] in front of each line.</summary>
    public static string ToText(IEnumerable<TranscriptSegment> segments, bool timestamps)
    {
        var sb = new StringBuilder();
        if (timestamps)
        {
            foreach (var s in segments) sb.Append('[').Append(s.StartText).Append("] ").AppendLine(s.Text);
            return sb.ToString();
        }
        // Without timestamps: flowing paragraphs, a new one roughly every 30 seconds at a sentence end.
        double paragraphStart = -1;
        foreach (var s in segments)
        {
            if (paragraphStart < 0) paragraphStart = s.Start;
            else sb.Append(' ');
            sb.Append(s.Text);
            if (s.Start - paragraphStart >= 30 && s.Text.Length > 0 && ".?!".Contains(s.Text[^1]))
            {
                sb.AppendLine().AppendLine();
                paragraphStart = -1;
            }
        }
        return sb.ToString().Trim() + Environment.NewLine;
    }

    /// <summary>Subtitle files keep the original cue timing rather than the merged rows.</summary>
    public static string ToSrt(IReadOnlyList<TranscriptCue> cues)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < cues.Count; i++)
        {
            sb.AppendLine((i + 1).ToString(CultureInfo.InvariantCulture));
            sb.Append(Stamp(cues[i].Start, ',')).Append(" --> ").AppendLine(Stamp(cues[i].End, ','));
            sb.AppendLine(cues[i].Text).AppendLine();
        }
        return sb.ToString();
    }

    public static string ToVtt(IReadOnlyList<TranscriptCue> cues)
    {
        var sb = new StringBuilder("WEBVTT").AppendLine().AppendLine();
        foreach (var c in cues)
        {
            sb.Append(Stamp(c.Start, '.')).Append(" --> ").AppendLine(Stamp(c.End, '.'));
            sb.AppendLine(c.Text).AppendLine();
        }
        return sb.ToString();
    }

    public static string ToJson(IEnumerable<TranscriptSegment> segments) =>
        JsonSerializer.Serialize(segments.Select(s => new { start = Math.Round(s.Start, 3), end = Math.Round(s.End, 3), text = s.Text }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Stamp(double seconds, char msSeparator)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, Math.Round(seconds * 1000)));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}{msSeparator}{t.Milliseconds:000}";
    }
}
