using System.Globalization;
using CommunityToolkit.Maui.Media;

namespace Faraday.App.Services;

/// <summary>
/// Dictation for the Remember and Ask pages: on-device speech recognition with partial results, so
/// the words appear while you speak. Results arrive on the main thread.
/// </summary>
public sealed class SpeechInput(ISpeechToText speech)
{
    private Action<string>? _onText;

    public bool IsListening => speech.CurrentState != SpeechToTextState.Stopped;

    /// <summary>Raised on the main thread when listening stops (by the user, silence or an error).</summary>
    public event EventHandler<string?>? Stopped;

    /// <summary>
    /// Starts listening; <paramref name="onText"/> gets the text so far, then the final text.
    /// Returns an error message instead when the microphone is not allowed or not available.
    /// </summary>
    public async Task<string?> StartAsync(Action<string> onText, CancellationToken ct = default)
    {
        if (!await speech.RequestPermissions(ct))
        {
            return "Faraday needs the microphone to listen. Allow it in the system settings.";
        }

        _onText = onText;
        speech.RecognitionResultUpdated -= OnUpdated;
        speech.RecognitionResultCompleted -= OnCompleted;
        speech.RecognitionResultUpdated += OnUpdated;
        speech.RecognitionResultCompleted += OnCompleted;

        try
        {
            await speech.StartListenAsync(new SpeechToTextOptions
            {
                Culture = CultureInfo.CurrentCulture,
                ShouldReportPartialResults = true,
            }, ct);
            return null;
        }
        catch (Exception ex)
        {
            Detach();
            return $"Speech recognition is not available: {ex.Message}";
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (IsListening) await speech.StopListenAsync(ct);
    }

    private void OnUpdated(object? sender, SpeechToTextRecognitionResultUpdatedEventArgs e)
    {
        var text = e.RecognitionResult;
        MainThread.BeginInvokeOnMainThread(() => _onText?.Invoke(text));
    }

    private void OnCompleted(object? sender, SpeechToTextRecognitionResultCompletedEventArgs e)
    {
        var result = e.RecognitionResult;
        var onText = _onText;
        Detach();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (result.IsSuccessful && !string.IsNullOrWhiteSpace(result.Text)) onText?.Invoke(result.Text);
            Stopped?.Invoke(this, result.IsSuccessful ? null : result.Exception?.Message);
        });
    }

    private void Detach()
    {
        speech.RecognitionResultUpdated -= OnUpdated;
        speech.RecognitionResultCompleted -= OnCompleted;
        _onText = null;
    }
}
