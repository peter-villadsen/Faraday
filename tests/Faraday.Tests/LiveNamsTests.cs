using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Relate;
using Xunit.Abstractions;

namespace Faraday.Tests;

/// <summary>
/// Calls the real NAMS service, so it is opt-in: runs only with FARADAY_LIVE_TESTS=1 and a key in
/// NEO4J_NAMS_KEY (or NAMS_API_KEY). It writes a message into that workspace.
/// </summary>
public sealed class LiveNamsFactAttribute : FactAttribute
{
    public LiveNamsFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FARADAY_LIVE_TESTS") != "1" || string.IsNullOrWhiteSpace(LiveNamsTests.Key))
        {
            Skip = "Set FARADAY_LIVE_TESTS=1 and NEO4J_NAMS_KEY to run tests against NAMS.";
        }
    }
}

[Trait("Category", "Live")]
public sealed class LiveNamsTests(ITestOutputHelper output) : IDisposable
{
    internal static string? Key =>
        Environment.GetEnvironmentVariable("NEO4J_NAMS_KEY") ?? Environment.GetEnvironmentVariable("NAMS_API_KEY");

    private readonly RelateKnowledgeStore _store = RelateKnowledgeStore.OpenInMemory();

    public void Dispose() => _store.Dispose();

    [LiveNamsFact]
    public async Task Memory_is_extracted_by_nams_and_mirrored_locally()
    {
        var settings = new FaradaySettings { NamsApiKey = Key! };
        var http = new RecordingFactory(output);
        var extractor = new NamsKnowledgeExtractor(new NamsClient(http, settings), settings);

        var memory = await _store.AddMemoryAsync(
            "Yesterday Jim Smith from Acme Logistics recommended Neo4j Aura to me at the Aarhus graph meetup.",
            DateTimeOffset.Now);
        var result = await extractor.ExtractAsync(memory);
        await _store.ApplyExtractionAsync(memory.Id, result);

        output.WriteLine("Entities: " + string.Join("; ", result.Entities.Select(e => $"{e.Name} ({e.Type})")));
        foreach (var fact in await _store.GetFactsAsync()) output.WriteLine("Fact: " + fact.Sentence);

        Assert.Equal(NamsKnowledgeExtractor.EngineName, result.Engine);
        Assert.Contains(result.Entities, e => e.Name.Contains("Jim", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A real HttpClient that logs each request and the start of each response body.</summary>
    private sealed class RecordingFactory(ITestOutputHelper output) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Recorder(output) { InnerHandler = new HttpClientHandler() })
        {
            BaseAddress = new Uri("https://memory.neo4jlabs.com/v1/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    private sealed class Recorder(ITestOutputHelper output) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (request.RequestUri!.AbsolutePath.EndsWith("extraction-status") && body.Contains("\"pending\"")) return response;
            output.WriteLine($"{request.Method} {request.RequestUri.PathAndQuery} -> {(int)response.StatusCode}\n  {body[..Math.Min(body.Length, 1200)]}");
            return response;
        }
    }
}
