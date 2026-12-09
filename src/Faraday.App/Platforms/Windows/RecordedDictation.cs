using Faraday.App.Services;
using Faraday.Infrastructure.AI;
using NAudio.Wave;

namespace Faraday.App.Platforms.Windows;

/// <summary>
/// Dictation on Windows: records the microphone until a pause (or a press of Stop), then has OpenAI transcribe it.
/// Windows' own speech recognizer only serves packaged apps, and Faraday runs unpackaged, so it hears nothing.
/// Plain microphone capture has no such limit.
/// </summary>
internal sealed class RecordedDictation(OpenAITranscriber transcriber)
{
    private static readonly WaveFormat Format = new(16000, 16, 1);
    private static readonly TimeSpan GiveUpWithoutSpeech = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);
    private const string Transcribing = "Transcribing…";

    private readonly Lock _lock = new();
    private WaveIn? _wave;
    private MemoryStream? _pcm;
    private TaskCompletionSource? _done;
    private Action<string>? _onText;
    private Action<string?>? _onStopped;
    private DateTime _started, _lastLoud;
    private bool _heard, _stopping;
    private double _floor = double.MaxValue;

    /// <summary>True from the start until the transcript is in (or the attempt failed).</summary>
    public bool IsActive => _done is { Task.IsCompleted: false };

    /// <summary>Starts recording; returns an error message instead when it can't.</summary>
    public string? Start(Action<string> onText, Action<string?> onStopped)
    {
        if (IsActive) return null;
        if (!transcriber.IsConfigured)
        {
            return "Speaking on Windows uses OpenAI to transcribe: enter an OpenAI key under Settings.";
        }
        if (WaveIn.DeviceCount == 0) return "No microphone found.";

        _onText = onText;
        _onStopped = onStopped;
        _pcm = new MemoryStream();
        _heard = _stopping = false;
        _floor = double.MaxValue;
        _started = _lastLoud = DateTime.UtcNow;
        _done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var wave = new WaveIn { WaveFormat = Format, BufferMilliseconds = 100 };
        wave.DataAvailable += OnData;
        wave.RecordingStopped += OnRecordingStopped;
        try
        {
            wave.StartRecording();
        }
        catch (Exception ex)
        {
            wave.Dispose();
            _done.TrySetResult();
            return $"Faraday can't use the microphone: {ex.Message}. Check Settings → Privacy & security → Microphone.";
        }
        _wave = wave;
        return null;
    }

    /// <summary>Stops recording and waits until the transcript has been handed over.</summary>
    public async Task StopAsync()
    {
        RequestStop();
        if (_done is { } done) await done.Task;
    }

    private void RequestStop()
    {
        lock (_lock)
        {
            if (_stopping || _wave is null) return;
            _stopping = true;
        }
        _wave.StopRecording();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        _pcm?.Write(e.Buffer, 0, e.BytesRecorded);

        // Speech or silence, from the loudness of this 100 ms against the quietest seen so far (the room).
        var level = Rms(e.Buffer, e.BytesRecorded);
        _floor = Math.Min(_floor, Math.Max(level, 30));
        var now = DateTime.UtcNow;
        if (level > Math.Max(_floor * 3.5, 400))
        {
            _heard = true;
            _lastLoud = now;
        }

        var pauseEnds = _heard && now - _lastLoud > SpeechInput.PauseEndsDictation;
        var nothingSaid = !_heard && now - _started > GiveUpWithoutSpeech;
        if (pauseEnds || nothingSaid || now - _started > Longest)
        {
            // Not from inside the capture callback.
            Task.Run(RequestStop);
        }
    }

    private async void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        var wave = _wave;
        _wave = null;
        wave?.Dispose();
        var pcm = _pcm;
        _pcm = null;
        string? error = e.Exception is null ? null : $"Recording stopped: {e.Exception.Message}";

        try
        {
            if (error is null && _heard && pcm is { Length: > 0 })
            {
                await OnMainThread(() => _onText?.Invoke(Transcribing));
                string text;
                try
                {
                    using var wav = ToWav(pcm);
                    text = await transcriber.TranscribeAsync(wav);
                }
                catch (Exception ex)
                {
                    text = "";
                    error = ErrorText.Describe(ex);
                }
                await OnMainThread(() => _onText?.Invoke(text));
            }
        }
        finally
        {
            var onStopped = _onStopped;
            _onText = null;
            _onStopped = null;
            await OnMainThread(() => onStopped?.Invoke(error));
            _done?.TrySetResult();
        }
    }

    private static Task OnMainThread(Action action) => MainThread.InvokeOnMainThreadAsync(action);

    private static double Rms(byte[] buffer, int count)
    {
        double sum = 0;
        var samples = count / 2;
        for (var i = 0; i + 1 < count; i += 2)
        {
            double s = BitConverter.ToInt16(buffer, i);
            sum += s * s;
        }
        return samples == 0 ? 0 : Math.Sqrt(sum / samples);
    }

    /// <summary>A 16 kHz, 16-bit mono WAV file around the recorded samples.</summary>
    private static MemoryStream ToWav(MemoryStream pcm)
    {
        var data = pcm.ToArray();
        var wav = new MemoryStream(44 + data.Length);
        using (var w = new BinaryWriter(wav, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)Format.Channels);
            w.Write(Format.SampleRate); w.Write(Format.AverageBytesPerSecond);
            w.Write((short)Format.BlockAlign); w.Write((short)Format.BitsPerSample);
            w.Write("data"u8); w.Write(data.Length); w.Write(data);
        }
        wav.Position = 0;
        return wav;
    }
}
