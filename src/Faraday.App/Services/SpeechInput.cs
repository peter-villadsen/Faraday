using System.Globalization;
using CommunityToolkit.Maui.Media;
using Faraday.Infrastructure.AI;

namespace Faraday.App.Services;

/// <summary>
/// Dictation for the Remember and Ask pages. Text and <see cref="Stopped"/> arrive on the main thread.
/// <list type="bullet">
/// <item>Android: the system's on-device recognizer, which shows the words while you speak.</item>
/// <item>Windows: Windows' recognizer serves only packaged apps and Faraday runs unpackaged, so the app records
///   the microphone until a pause and OpenAI transcribes it (see <c>RecordedDictation</c>).</item>
/// </list>
/// </summary>
public sealed class SpeechInput
{
    /// <summary>How long a pause ends dictation on Windows.</summary>
    public static readonly TimeSpan PauseEndsDictation = TimeSpan.FromSeconds(2);

    private readonly ISpeechToText _speech;
    private Action<string>? _onText;
#if WINDOWS
    private readonly Platforms.Windows.RecordedDictation _recorder;
#endif

    public SpeechInput(ISpeechToText speech, OpenAITranscriber transcriber)
    {
        _speech = speech;
#if WINDOWS
        _recorder = new Platforms.Windows.RecordedDictation(transcriber);
#endif
    }

#if WINDOWS
    public bool IsListening => _recorder.IsActive;
#else
    public bool IsListening => _speech.CurrentState != SpeechToTextState.Stopped;
#endif

    /// <summary>Raised on the main thread when listening stops (by the user, a pause or an error), with an error message or null.</summary>
    public event EventHandler<string?>? Stopped;

    /// <summary>
    /// Starts listening; <paramref name="onText"/> gets the text so far, then the final text. Returns an error
    /// message instead when the microphone or recognizer is not available. When <paramref name="ct"/> is cancelled
    /// during the start, returns null without listening.
    /// </summary>
    public async Task<string?> StartAsync(Action<string> onText, CancellationToken ct = default)
    {
#if WINDOWS
        await Task.CompletedTask;
        return _recorder.Start(onText, error => Stopped?.Invoke(this, error));
#else
        try
        {
            if (!await _speech.RequestPermissions(ct))
            {
                return "Faraday needs the microphone to listen. Allow it in the system settings.";
            }

            _onText = onText;
            _speech.RecognitionResultUpdated -= OnUpdated;
            _speech.RecognitionResultCompleted -= OnCompleted;
            _speech.RecognitionResultUpdated += OnUpdated;
            _speech.RecognitionResultCompleted += OnCompleted;

            await _speech.StartListenAsync(new SpeechToTextOptions
            {
                Culture = CultureInfo.CurrentCulture,
                ShouldReportPartialResults = true,
            }, ct);

            if (ct.IsCancellationRequested) await AbandonAsync();
            return null;
        }
        catch (OperationCanceledException)
        {
            await AbandonAsync();
            return null;
        }
        catch (Exception ex)
        {
            Detach();
            return $"Speech recognition is not available: {ex.Message}";
        }
#endif
    }

    /// <summary>Stops listening; on Windows, returns once the transcript is in the text.</summary>
    public async Task StopAsync(CancellationToken ct = default)
    {
        try
        {
#if WINDOWS
            await _recorder.StopAsync();
#else
            await _speech.StopListenAsync(ct);
#endif
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Faraday: stopping dictation: {ex.Message}");
        }
    }

    /// <summary>A start the user cancelled: make sure nothing is left listening.</summary>
    private async Task AbandonAsync()
    {
        Detach();
        await StopAsync();
    }

    private void OnUpdated(object? sender, SpeechToTextRecognitionResultUpdatedEventArgs e)
    {
        var text = e.RecognitionResult;
        MainThread.BeginInvokeOnMainThread(() => _onText?.Invoke(text));
    }

    private void OnCompleted(object? sender, SpeechToTextRecognitionResultCompletedEventArgs e)
    {
        var result = e.RecognitionResult;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var onText = _onText;
            Detach();
            if (result.IsSuccessful && !string.IsNullOrWhiteSpace(result.Text)) onText?.Invoke(result.Text);
            var error = result.IsSuccessful || result.Exception is null or TaskCanceledException ? null : result.Exception.Message;
            Stopped?.Invoke(this, error);
        });
    }

    private void Detach()
    {
        _speech.RecognitionResultUpdated -= OnUpdated;
        _speech.RecognitionResultCompleted -= OnCompleted;
        _onText = null;
    }
}
