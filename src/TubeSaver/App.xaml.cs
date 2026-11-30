using System.Windows.Threading;

namespace TubeSaver;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Registered by VideoDesk-Setup as the uninstall command in Windows Settings → Apps.
        if (e.Args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Uninstaller.Run(quiet: e.Args.Contains("--quiet", StringComparer.OrdinalIgnoreCase)));
            return;
        }

        // Laptops with two GPUs (Intel + NVIDIA) can leave WPF windows blank under GPU rendering, so the
        // app draws on the CPU, which is plenty for this UI. --gpu switches GPU rendering back on.
        if (!e.Args.Contains("--gpu", StringComparer.OrdinalIgnoreCase))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        AppPaths.EnsureCreated();
        AppPaths.RedirectTemp();
        AppPaths.CleanStaleJobTemp();

        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Error("Unobserved task exception", ex.Exception); ex.SetObserved(); };

        Services = new AppServices();
        ThemeHelper.Apply(Services.Settings.Current.Theme);

        // Headless check used during development: VideoDesk.exe --selftest <url> [--audio] [--fetch-only]
        var selfTest = Array.IndexOf(e.Args, "--selftest");
        if (selfTest >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var code = await SelfTest.RunAsync(Services, e.Args.Skip(selfTest + 1).ToArray());
            Shutdown(code);
            return;
        }

        // VideoDesk.exe <link> pre-fills the link (the desktop equivalent of "Share → VideoDesk").
        var initialUrl = e.Args.Select(UrlTools.Normalize).FirstOrDefault(u => u != null);
        var window = new MainWindow(new MainViewModel(Services, initialUrl));
        MainWindow = window;
        window.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message + "\n\nDetails are in data\\tubesaver.log.",
            "VideoDesk", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
