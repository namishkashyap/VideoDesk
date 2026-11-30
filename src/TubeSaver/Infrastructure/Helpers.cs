using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace TubeSaver;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute == null ? null : _ => canExecute()) { }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        try { _execute(parameter); }
        catch (Exception ex)
        {
            Log.Error("Command failed", ex);
            MessageBox.Show(ex.Message, "VideoDesk", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private bool _running;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute == null ? null : _ => canExecute()) { }

    public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _running = true;
        CommandManager.InvalidateRequerySuggested();
        try { await _execute(parameter); }
        catch (Exception ex)
        {
            Log.Error("Command failed", ex);
            MessageBox.Show(ex.Message, "VideoDesk", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _running = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var file = AppPaths.LogFile;
                if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}

public static class Fmt
{
    public static string Bytes(long bytes)
    {
        if (bytes <= 0) return "—";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + units[i];
    }

    /// <summary>YouTube-style short counts: 950, 12.3K, 4.5M, 1.2B.</summary>
    public static string Count(long n)
    {
        var c = CultureInfo.CurrentCulture;
        double a = Math.Abs(n);
        if (a < 1_000) return n.ToString(c);
        if (a < 1_000_000) return (n / 1_000d).ToString(a < 10_000 ? "0.#" : "0", c) + "K";
        if (a < 1_000_000_000) return (n / 1_000_000d).ToString(a < 100_000_000 ? "0.#" : "0", c) + "M";
        return (n / 1_000_000_000d).ToString("0.##", c) + "B";
    }

    public static string Percent(double? ratio) =>
        ratio is double r ? (r * 100).ToString(r < 0.001 ? "0.000" : r < 0.1 ? "0.00" : "0.0", CultureInfo.CurrentCulture) + "%" : "—";

    public static string Ago(DateTime when)
    {
        var d = (DateTime.Now - when).TotalDays;
        if (d < 1) return "today";
        if (d < 2) return "yesterday";
        if (d < 30) return $"{(int)d} days ago";
        if (d < 365) { var m = (int)(d / 30.4); return m <= 1 ? "1 month ago" : $"{m} months ago"; }
        var y = (int)(d / 365.25);
        return y <= 1 ? "1 year ago" : $"{y} years ago";
    }

    /// <summary>Makes a string safe as a Windows file name.</summary>
    public static string SafeFileName(string name, int max = 100)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        if (s.Length > max) s = s[..max].Trim();
        return s.Length == 0 ? "untitled" : s;
    }

    public static string Duration(double? seconds)
    {
        if (seconds is null or <= 0) return "";
        var t = TimeSpan.FromSeconds(Math.Round(seconds.Value));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}

public static class UrlTools
{
    private static readonly Regex HttpUrl = new(@"https?://[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BareYouTube = new(@"^(www\.|m\.|music\.)?(youtube\.com|youtu\.be)/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VideoId = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);

    /// <summary>Pull a usable link out of whatever was pasted (shared text often has a title before the URL).</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        var m = HttpUrl.Match(t);
        if (m.Success) t = m.Value;
        else if (BareYouTube.IsMatch(t)) t = "https://" + t;
        else if (VideoId.IsMatch(t)) t = "https://www.youtube.com/watch?v=" + t;
        else return null;

        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (!uri.Host.Contains('.')) return null;
        return t;
    }

    public static bool IsYouTube(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase) ||
         u.Host.EndsWith("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A link that points at one specific video (watch?v=, youtu.be, shorts) is downloaded as that
    /// video even if it also carries a list= parameter. Only playlist/channel links list entries.
    /// </summary>
    public static bool IsSingleVideo(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)) return true;
        var path = u.AbsolutePath.ToLowerInvariant();
        if (path.StartsWith("/shorts/") || path.StartsWith("/live/") || path.StartsWith("/embed/")) return true;
        return Regex.IsMatch(u.Query, @"(^|[?&])v=", RegexOptions.IgnoreCase);
    }
}

public static class ProcessUtil
{
    public static void KillTree(Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
        catch { /* already gone */ }
    }

    public static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) { Log.Info($"Couldn't delete {dir}: {ex.Message}"); }
    }
}

public static class FileActions
{
    public static void Open(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void ShowInFolder(string path)
    {
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
        else
        {
            var dir = Path.GetDirectoryName(path);
            if (dir != null && Directory.Exists(dir)) Process.Start("explorer.exe", $"\"{dir}\"");
        }
    }

    /// <summary>The desktop stand-in for "share": puts the file on the clipboard to paste into any app.</summary>
    public static void CopyFileToClipboard(string path) =>
        Clipboard.SetFileDropList(new StringCollection { path });
}

/// <summary>
/// Applies the Fluent theme (Light, Dark or System) plus VideoDesk's own palette: an indigo brand colour
/// and the surfaces, strokes and text colours the custom styles in App.xaml use (keys starting with "Vd").
/// Fluent's accent brushes are overridden too, so checkboxes and accent buttons match the brand.
/// </summary>
public static class ThemeHelper
{
    private static string _theme = "System";
    private static bool _listening;

    public static bool IsDark { get; private set; }

#pragma warning disable WPF0001
    public static void Apply(string theme)
    {
        if (Application.Current == null) return;
        _theme = theme;
        Application.Current.ThemeMode = theme switch
        {
            "Light" => ThemeMode.Light,
            "Dark" => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
        IsDark = theme == "Dark" || (theme != "Light" && SystemUsesDarkTheme());
        ApplyPalette(IsDark);

        if (!_listening)
        {
            _listening = true;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && _theme == "System")
                    Application.Current?.Dispatcher.BeginInvoke(() => Apply(_theme));
            };
        }
    }
#pragma warning restore WPF0001

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private static void ApplyPalette(bool dark)
    {
        var r = Application.Current.Resources;
        void Set(string key, string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            r[key] = brush;
        }

        // name                 light        dark
        var palette = new (string Key, string Light, string Dark)[]
        {
            ("VdPageBrush",        "#F7F8FC", "#141519"),
            ("VdSurfaceBrush",     "#FFFFFF", "#1E1F25"),
            ("VdSurfaceAltBrush",  "#F3F4F8", "#272830"),
            ("VdHoverBrush",       "#EEF0F6", "#2D2E37"),
            ("VdStrokeBrush",      "#E2E4EC", "#353641"),
            ("VdStrokeStrongBrush","#CDD0DB", "#4A4B57"),
            ("VdTextBrush",        "#14152B", "#F1F1F5"),
            ("VdTextSecondaryBrush","#5E6176", "#A9ABB8"),
            ("VdTextTertiaryBrush","#8B8EA0", "#7D8090"),
            ("VdBrandBrush",       "#3525E6", "#7C72FF"),
            ("VdBrandHoverBrush",  "#2A1BC6", "#9189FF"),
            ("VdBrandPressedBrush","#2316A6", "#6A5FF0"),
            ("VdBrandSoftBrush",   "#EFEEFE", "#26244A"),
            ("VdBrandSoftStrongBrush","#E2DFFD", "#322E61"),
            ("VdBrandTextBrush",   "#2F20D6", "#B4AEFF"),
            ("VdOnBrandBrush",     "#FFFFFF", "#FFFFFF"),
            ("VdSuccessBrush",     "#16A34A", "#4ADE80"),
            ("VdSuccessSoftBrush", "#DCFCE7", "#173A27"),
            ("VdDangerBrush",      "#DC2626", "#F87171"),
            ("VdDangerSoftBrush",  "#FEE7E7", "#3F1D20"),
            ("VdWarningSoftBrush", "#FEF6DC", "#3A3117"),

            // Fluent's accent, so standard controls (checkboxes, accent buttons, progress bars) use the brand colour.
            ("AccentFillColorDefaultBrush",    "#3525E6", "#7C72FF"),
            ("AccentFillColorSecondaryBrush",  "#E62A1BC6", "#E69189FF"),
            ("AccentFillColorTertiaryBrush",   "#CC2316A6", "#CC6A5FF0"),
            ("AccentTextFillColorPrimaryBrush","#2F20D6", "#B4AEFF"),
            ("AccentTextFillColorSecondaryBrush","#2316A6", "#C9C4FF"),
            ("AccentTextFillColorTertiaryBrush","#3525E6", "#9189FF"),
            ("TextOnAccentFillColorPrimaryBrush","#FFFFFF", "#FFFFFF"),
            ("TextOnAccentFillColorSecondaryBrush","#E6FFFFFF", "#E6FFFFFF"),
            ("SystemFillColorAttentionBrush",  "#3525E6", "#7C72FF"),
        };
        foreach (var (key, light, darkHex) in palette) Set(key, dark ? darkHex : light);

        // The Fluent theme derives checkboxes, radio buttons, sliders and accent buttons from the system
        // accent colours; replacing those keys makes them indigo instead of the Windows accent.
        var accents = new (object ColorKey, object BrushKey, string Hex)[]
        {
            (SystemColors.AccentColorKey, SystemColors.AccentColorBrushKey, "#3525E6"),
            (SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight1BrushKey, "#5246EE"),
            (SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight2BrushKey, "#7C72FF"),
            (SystemColors.AccentColorLight3Key, SystemColors.AccentColorLight3BrushKey, "#A9A3FF"),
            (SystemColors.AccentColorDark1Key, SystemColors.AccentColorDark1BrushKey, "#2A1BC6"),
            (SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark2BrushKey, "#2015A0"),
            (SystemColors.AccentColorDark3Key, SystemColors.AccentColorDark3BrushKey, "#170E78"),
        };
        foreach (var (colorKey, brushKey, hex) in accents)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            r[colorKey] = color;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            r[brushKey] = brush;
        }
    }
}
