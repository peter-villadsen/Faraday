using Faraday.App.Services;
using Faraday.Core;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Processing;

namespace Faraday.App;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly IKnowledgeStore _store;
    private readonly MemoryProcessor _processor;
    private readonly SettingsService _settings;
    private readonly NamsGraphSync _sync;

    public App(AppShell shell, IKnowledgeStore store, MemoryProcessor processor, SettingsService settings, NamsGraphSync sync)
    {
        InitializeComponent();
        _shell = shell;
        _store = store;
        _processor = processor;
        _settings = settings;
        _sync = sync;

        // A new key may unblock memories that were waiting for one.
        settings.Settings.Changed += (_, _) => _processor.Signal();
        // Back online: try the outbox again.
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet) _processor.Signal();
        };
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            await _settings.LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorText.Describe(ex);
        }
        _processor.Start();
        _processor.Signal();
        await PullFromNamsAsync();
    }

    /// <summary>Brings in what other devices told NAMS, so this device's graph is complete.</summary>
    private async Task PullFromNamsAsync()
    {
        try
        {
            await _sync.PullAsync();
        }
        catch (Exception ex)
        {
            // Offline or NAMS unavailable: the local graph still works; the Graph tab tries again.
            System.Diagnostics.Debug.WriteLine($"Faraday: NAMS pull failed: {ErrorText.Describe(ex)}");
        }
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // Faraday's portrait first, then the app.
        var intro = new Pages.IntroPage();
        var window = new Window(intro) { Title = "Faraday" };
        intro.Loaded += async (_, _) =>
        {
            await intro.WaitAsync();
            window.Page = _shell;
        };
        // Flush the graph to disk whenever the app goes to the background.
        window.Stopped += (_, _) => Checkpoint();
        window.Destroying += (_, _) => Checkpoint();
        // Back in the foreground: try the outbox again.
        window.Resumed += (_, _) => _processor.Signal();
#if WINDOWS
        ShapeLikeAPhone(window);
#endif
        return window;
    }

    private void Checkpoint()
    {
        try { _store.Checkpoint(); }
        catch (Exception ex) { ErrorText.Describe(ex); }
    }

#if WINDOWS
    /// <summary>
    /// On Windows the app opens as a phone-sized window, so it looks and behaves like the Android app.
    /// Start it with <c>--desktop</c> for a normal window.
    /// </summary>
    private static void ShapeLikeAPhone(Window window)
    {
        if (Environment.GetCommandLineArgs().Contains("--desktop", StringComparer.OrdinalIgnoreCase)) return;

        window.Title = "Faraday · desktop preview of the Android app";
        var display = DeviceDisplay.Current.MainDisplayInfo;
        double screenWidth = display.Width / display.Density;
        double screenHeight = display.Height / display.Density;

        window.Width = 430;
        window.Height = Math.Min(900, screenHeight - 80);
        window.MinimumWidth = 360;
        window.MinimumHeight = 560;
        window.X = Math.Max(0, (screenWidth - window.Width) / 2);
        window.Y = Math.Max(0, (screenHeight - window.Height) / 2 - 20);
    }
#endif
}
