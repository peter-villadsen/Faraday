using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.AI;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Relate;

namespace Faraday.Tests;

/// <summary>
/// Calls OpenAI, so it is opt-in: runs only with FARADAY_LIVE_TESTS=1 and a key in OpenAIBearerToken.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FARADAY_LIVE_TESTS") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OpenAIBearerToken")))
        {
            Skip = "Set FARADAY_LIVE_TESTS=1 and OpenAIBearerToken to run tests against OpenAI.";
        }
    }
}

[Trait("Category", "Live")]
public sealed class LiveOpenAITests : IDisposable
{
    private readonly RelateKnowledgeStore _store = RelateKnowledgeStore.OpenInMemory();
    private readonly FaradaySettings _settings = new()
    {
        OpenAIApiKey = Environment.GetEnvironmentVariable("OpenAIBearerToken") ?? "",
    };

    public void Dispose() => _store.Dispose();

    [LiveFact]
    public async Task Remember_then_ask()
    {
        var chat = new ChatClientProvider(_settings);
        var extractor = new OpenAIKnowledgeExtractor(chat);
        var created = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.FromHours(1));
        var memory = await _store.AddMemoryAsync("Yesterday Jim recommended Neo4j Aura.", created);

        var result = await extractor.ExtractAsync(memory);
        await _store.ApplyExtractionAsync(memory.Id, result);

        var facts = await _store.GetFactsAsync();
        Assert.Contains(facts, f => f.Subject == "Jim" && f.SubjectType == EntityTypes.Person && f.Object == "Neo4j Aura");
        Assert.Contains(facts, f => f.When == "2026-12-07");

        var nams = new NamsClient(new NoHttp(), _settings);   // no NAMS key: answers from the local graph
        var answer = await new GraphAnswerService(_store, chat, nams).AskAsync("What did Jim recommend?");
        Assert.Contains("Neo4j Aura", answer.Text);
        Assert.Contains("Jim", answer.Text);   // Jim recommended it, not the user
        Assert.NotEmpty(answer.Facts);
        Console.WriteLine($"Facts: {string.Join("; ", facts.Select(f => f.Sentence))}\nAnswer: {answer.Text}");
    }

    private sealed class NoHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("No HTTP expected.");
    }
}
