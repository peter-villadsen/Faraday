namespace Faraday.App.Pages;

/// <summary>
/// Shown for a moment at start-up, after the system splash: Faraday's portrait, then the app.
/// Tapping skips it.
/// </summary>
public partial class IntroPage : ContentPage
{
    private static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(2.2);
    private readonly TaskCompletionSource _done = new();

    public IntroPage()
    {
        InitializeComponent();
    }

    /// <summary>Completes when the intro has been shown long enough or was tapped.</summary>
    public async Task WaitAsync()
    {
        await Task.WhenAny(Task.Delay(ShowFor), _done.Task);
        await Root.FadeToAsync(0, 250, Easing.CubicIn);
    }

    private void OnTapped(object? sender, TappedEventArgs e) => _done.TrySetResult();
}
