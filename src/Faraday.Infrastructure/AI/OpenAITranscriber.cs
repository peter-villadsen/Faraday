using Faraday.Core;
using OpenAI.Audio;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// Turns recorded speech into text with OpenAI. Used for dictation on Windows, where the system's own speech
/// recognizer is only available to packaged apps and Faraday runs unpackaged.
/// </summary>
public sealed class OpenAITranscriber(FaradaySettings settings)
{
    public const string Model = "gpt-4o-mini-transcribe";

    public bool IsConfigured => settings.HasOpenAI;

    /// <summary>Transcribes a WAV recording; returns the text, trimmed, or "" when nothing was said.</summary>
    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        if (!settings.HasOpenAI)
        {
            throw new NotConfiguredException("Speaking on Windows uses OpenAI to transcribe: enter an OpenAI key under Settings.");
        }

        var client = new AudioClient(Model, settings.OpenAIApiKey.Trim());
        var result = await client.TranscribeAudioAsync(wav, "speech.wav", new AudioTranscriptionOptions(), ct);
        return result.Value.Text?.Trim() ?? "";
    }
}
