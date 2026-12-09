using Faraday.Core;
using Microsoft.Extensions.AI;
using OpenAI.Chat;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// Hands out an <see cref="IChatClient"/> for the OpenAI key and model in <see cref="FaradaySettings"/>,
/// rebuilt when either changes. Everything else talks to <see cref="IChatClient"/> only, so another
/// provider is a change here.
/// </summary>
public sealed class ChatClientProvider(FaradaySettings settings)
{
    private readonly Lock _lock = new();
    private (string Key, string Model, IChatClient Client)? _current;

    public bool IsConfigured => settings.HasOpenAI;

    public IChatClient GetClient()
    {
        if (!settings.HasOpenAI)
        {
            throw new NotConfiguredException("No OpenAI API key: enter one under Settings.");
        }

        var key = settings.OpenAIApiKey.Trim();
        var model = string.IsNullOrWhiteSpace(settings.OpenAIModel) ? FaradaySettings.DefaultOpenAIModel : settings.OpenAIModel.Trim();
        lock (_lock)
        {
            if (_current is { } c && c.Key == key && c.Model == model) return c.Client;

            _current?.Client.Dispose();
            var client = new ChatClient(model, key).AsIChatClient();
            _current = (key, model, client);
            return client;
        }
    }
}
