using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Media;
using Faraday.App.Pages;
using Faraday.App.Services;
using Faraday.App.ViewModels;
using Faraday.Core;
using Faraday.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Faraday.App;

public static class MauiProgram
{
    public static string StoreFolder => Path.Combine(FileSystem.AppDataDirectory, "faraday-graph");

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                fonts.AddFont("CascadiaMono.ttf", "Mono");
            });

        var services = builder.Services;
        services.AddSingleton<FaradaySettings>();
        services.AddSingleton<SettingsService>();
        services.AddFaradayInfrastructure(StoreFolder);

        services.AddSingleton<ISpeechToText>(SpeechToText.Default);
        services.AddSingleton<SpeechInput>();

        services.AddSingleton<AppShell>();
        services.AddSingleton<CaptureViewModel>();
        services.AddSingleton<GraphViewModel>();
        services.AddSingleton<AskViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<CapturePage>();
        services.AddSingleton<GraphPage>();
        services.AddSingleton<AskPage>();
        services.AddSingleton<SettingsPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
