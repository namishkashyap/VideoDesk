namespace TubeSaver;

/// <summary>Turns raw yt-dlp error output into a message a person can act on.</summary>
public static class ErrorMapper
{
    public const string UpdateHint = "Go to Settings → Update yt-dlp, then try again.";

    public static string Friendly(string output)
    {
        var o = output.ToLowerInvariant();
        bool Has(params string[] needles) => needles.Any(n => o.Contains(n));

        if (Has("is not a valid url", "unsupported url", "not a valid youtube url", "incomplete youtube id"))
            return "That link isn't a supported YouTube video or playlist. Check it and try again.";
        if (Has("private video", "this video is private"))
            return "This video is private, so it can't be downloaded.";
        if (Has("sign in to confirm your age", "age-restricted", "inappropriate for some users", "age restricted"))
            return "This video is age-restricted. YouTube requires a signed-in account for it, so VideoDesk can't download it.";
        if (Has("confirm you’re not a bot", "confirm you're not a bot", "not a bot"))
            return "YouTube is asking to confirm this isn't a bot. Wait a while and try again. If it keeps happening: " + UpdateHint;
        if (Has("members-only", "join this channel", "available to this channel's members"))
            return "This video is for channel members only.";
        if (Has("this live event will begin", "premieres in", "premiere will begin"))
            return "This video hasn't started yet (scheduled premiere or live event).";
        if (Has("is live", "live stream") && Has("not supported", "cannot download"))
            return "Live streams can't be downloaded while they're live.";
        if (Has("video unavailable", "video is unavailable", "has been removed", "no longer available", "account associated with this video has been terminated", "not available in your country", "blocked it in your country", "copyright claim"))
            return "This video is unavailable (removed, blocked in your country, or deleted).";
        if (Has("http error 404", "playlist does not exist", "the playlist does not exist"))
            return "Nothing was found at that link. It may have been deleted.";
        if (Has("getaddrinfo failed", "failed to resolve", "name or service not known", "no address associated",
                "network is unreachable", "temporary failure in name resolution", "connection refused",
                "connection reset", "timed out", "winerror 10060", "winerror 10061", "winerror 11001", "unable to connect"))
            return "Couldn't reach YouTube. Check your internet connection and try again.";
        if (Has("http error 429", "too many requests"))
            return "YouTube is rate-limiting requests (HTTP 429). Wait a few minutes and try again.";
        if (Has("requested format is not available"))
            return "That quality or format isn't available for this video. Pick another quality, or: " + UpdateHint;
        if (Has("ffmpeg") && Has("not found", "not installed", "could not find"))
            return "ffmpeg is missing. Put ffmpeg.exe in VideoDesk's tools folder (see Settings → Tools).";
        if (Has("no space left", "errno 28", "disk full", "winerror 112"))
            return "The disk is full. Free some space or choose another download folder in Settings.";
        if (Has("permission denied", "winerror 5", "access is denied"))
            return "VideoDesk couldn't write to the download folder. Choose another folder in Settings.";
        if (Has("nsig", "signature extraction", "unable to extract", "failed to extract any player response",
                "http error 403", "precondition check failed", "player response", "js challenge", "jsc", "update yt-dlp", "please report this issue"))
            return "YouTube changed something that this version of yt-dlp can't handle yet. " + UpdateHint;

        var last = LastErrorLine(output);
        return string.IsNullOrEmpty(last)
            ? "The download failed for an unknown reason. Try again, or: " + UpdateHint
            : last;
    }

    public static string? LastErrorLine(string output)
    {
        var line = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase));
        if (line == null) return null;
        line = line["ERROR:".Length..].Trim();
        // "[youtube] abc123: message" → "message"
        var idx = line.IndexOf("]", StringComparison.Ordinal);
        if (line.StartsWith('[') && idx > 0)
        {
            line = line[(idx + 1)..].Trim();
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && colon < 20 && !line[..colon].Contains(' ')) line = line[(colon + 2)..];
        }
        return line.Length > 300 ? line[..300] + "…" : line;
    }
}
