using System.Net;
using System.Net.Http;

namespace TubeSaver;

internal static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }

    /// <summary>Write to a temp file and swap it in, so a crash mid-save can't corrupt the data.</summary>
    public static void Write<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

public sealed class SettingsService
{
    public AppSettings Current { get; private set; } = new();

    public string DownloadFolder =>
        string.IsNullOrWhiteSpace(Current.DownloadFolder) ? AppPaths.DefaultDownloadDir : Current.DownloadFolder!;

    public void Load()
    {
        try { Current = JsonStore.Read<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings(); }
        catch (Exception ex) { Log.Error("Settings file unreadable, using defaults", ex); Current = new AppSettings(); }
        Current.MaxConcurrentDownloads = Math.Clamp(Current.MaxConcurrentDownloads, 1, 5);
        if (Current.UpdateChannel is not ("stable" or "nightly")) Current.UpdateChannel = "stable";
    }

    public void Save()
    {
        try { JsonStore.Write(AppPaths.SettingsFile, Current); }
        catch (Exception ex) { Log.Error("Couldn't save settings", ex); }
    }
}

/// <summary>Download history kept in data\history.json. Must be used from the UI thread.</summary>
public sealed class HistoryService
{
    public ObservableCollection<HistoryItem> Items { get; } = new();

    public void Load()
    {
        try
        {
            var list = JsonStore.Read<List<HistoryItem>>(AppPaths.HistoryFile) ?? new();
            foreach (var item in list.OrderByDescending(i => i.DownloadedAt)) Items.Add(item);
        }
        catch (Exception ex) { Log.Error("History file unreadable", ex); }
    }

    public void Add(HistoryItem item)
    {
        Items.Insert(0, item);
        Save();
    }

    public void Remove(HistoryItem item)
    {
        Items.Remove(item);
        if (item.ThumbnailPath != null && Items.All(i => i.ThumbnailPath != item.ThumbnailPath))
            try { File.Delete(item.ThumbnailPath); } catch { }
        Save();
    }

    public void Clear()
    {
        foreach (var item in Items.ToList()) Remove(item);
    }

    private void Save()
    {
        try { JsonStore.Write(AppPaths.HistoryFile, Items.ToList()); }
        catch (Exception ex) { Log.Error("Couldn't save history", ex); }
    }
}

/// <summary>
/// Thumbnails are fetched with HttpClient and decoded in memory. (Letting WPF load an image URL
/// itself would go through the WinINet cache in the user profile.)
/// </summary>
public static class Thumbnails
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) VideoDesk/1.0");
        return client;
    }

    public static async Task<BitmapImage?> LoadAsync(string? url, int decodeWidth, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
            return Decode(bytes, decodeWidth);
        }
        catch (Exception ex)
        {
            Log.Info($"Thumbnail not loaded ({url}): {ex.Message}");
            return null;
        }
    }

    public static BitmapImage? FromFile(string? path, int decodeWidth = 240)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try { return Decode(File.ReadAllBytes(path), decodeWidth); }
        catch { return null; }
    }

    public static async Task<string?> SaveAsync(string? url, string key)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
            if (Decode(bytes, 32) == null) return null; // not an image WPF can show
            var safe = new string(key.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
            if (safe.Length == 0) safe = Guid.NewGuid().ToString("N");
            var path = Path.Combine(AppPaths.ThumbsDir, safe + ".jpg");
            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex)
        {
            Log.Info($"Thumbnail not saved ({url}): {ex.Message}");
            return null;
        }
    }

    private static BitmapImage? Decode(byte[] bytes, int decodeWidth)
    {
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
