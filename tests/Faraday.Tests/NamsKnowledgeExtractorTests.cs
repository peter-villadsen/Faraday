using System.Net;
using System.Text;
using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Nams;

namespace Faraday.Tests;

public sealed class NamsKnowledgeExtractorTests
{
    /// <summary>Answers NAMS requests from a table of "METHOD path-prefix" → JSON, and records them.</summary>
    private sealed class FakeNams : HttpMessageHandler, IHttpClientFactory
    {
        public List<(HttpMethod Method, string PathAndQuery, string? Body, HttpRequestMessage Request)> Requests { get; } = [];
        public Dictionary<string, Func<string>> Routes { get; } = new();

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add((request.Method, path, body, request));
            var route = Routes.Keys.Where(k => $"{request.Method} {path}".StartsWith(k)).OrderByDescending(k => k.Length).FirstOrDefault();
            return route is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"no route"}""") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Routes[route](), Encoding.UTF8, "application/json") };
        }
    }

    private static (NamsKnowledgeExtractor Extractor, FakeNams Fake, FaradaySettings Settings) Create()
    {
        var settings = new FaradaySettings { NamsApiKey = "nams_test", NamsWorkspaceId = "ws_1" };
        var fake = new FakeNams();
        var client = new NamsClient(fake, settings);
        return (new NamsKnowledgeExtractor(client, settings) { PollInterval = TimeSpan.FromMilliseconds(1) }, fake, settings);
    }

    [Fact]
    public async Task Sends_the_memory_waits_for_extraction_and_reads_back_entities_and_relationships()
    {
        var (extractor, fake, settings) = Create();
        int polls = 0;
        fake.Routes["POST /v1/conversations/conv-1/messages"] = () => """{"id":"msg-9","conversationId":"conv-1","role":"user","content":"x"}""";
        fake.Routes["POST /v1/conversations"] = () => """{"id":"conv-1","userId":"faraday-user"}""";
        fake.Routes["GET /v1/conversations/conv-1/extraction-status"] = () => ++polls < 3
            ? """{"messages":[{"id":"msg-9","status":"processing"}]}"""
            : """{"messages":[{"id":"msg-9","status":"done"}],"summary":{"done":1}}""";
        fake.Routes["GET /v1/entities?"] = () => """
            {"entities":[
              {"id":"e-jim","name":"Jim","type":"PERSON"},
              {"id":"e-old","name":"Old thing","type":"OBJECT"}
            ],"next_cursor":null}
            """;
        fake.Routes["GET /v1/entities/e-jim/history"] = () => """{"entityId":"e-jim","mentions":[{"messageId":"msg-9"}]}""";
        fake.Routes["GET /v1/entities/e-old/history"] = () => """{"entityId":"e-old","mentions":[{"messageId":"msg-1"}]}""";
        fake.Routes["GET /v1/entities/e-jim?"] = () => """
            {"id":"e-jim","name":"Jim","type":"PERSON","relationships":[
              {"id":"r1","direction":"out","relationshipType":"RECOMMENDED","predicate":"recommended",
               "targetId":"e-aura","targetName":"Neo4j Aura","targetType":"OBJECT","confidence":0.8},
              {"id":"r2","direction":"in","relationshipType":"KNOWS","targetId":"e-ann","targetName":"Ann","targetType":"PERSON"}
            ]}
            """;

        var memory = new MemoryRecord("memory-1", "Yesterday Jim recommended Neo4j Aura.", DateTimeOffset.Now, MemoryStatus.Processing);
        var result = await extractor.ExtractAsync(memory);

        Assert.Equal("NAMS", result.Engine);
        Assert.Equal("msg-9", result.ExternalId);
        Assert.Equal(["Ann", "Jim", "Neo4j Aura"], result.Entities.Select(e => e.Name).Order());
        Assert.Equal(EntityTypes.Person, result.Entities.Single(e => e.Key == "e-jim").Type);

        var recommended = result.Relationships.Single(r => r.Type == "RECOMMENDED");
        Assert.Equal(("e-jim", "e-aura", 0.8), (recommended.SourceKey, recommended.TargetKey, recommended.Confidence));
        var knows = result.Relationships.Single(r => r.Type == "KNOWS");
        Assert.Equal(("e-ann", "e-jim"), (knows.SourceKey, knows.TargetKey));

        Assert.Equal("conv-1", settings.NamsConversationId);
        Assert.Equal(3, polls);
        // Jim is named in the text, so only the other candidate's history is checked.
        Assert.DoesNotContain(fake.Requests, r => r.PathAndQuery.StartsWith("/v1/entities/e-jim/history"));
        Assert.Contains(fake.Requests, r => r.PathAndQuery.StartsWith("/v1/entities/e-old/history"));
        var post = fake.Requests.Single(r => r.PathAndQuery == "/v1/conversations/conv-1/messages");
        Assert.Equal("Bearer nams_test", post.Request.Headers.Authorization!.ToString());
        Assert.Equal("ws_1", post.Request.Headers.GetValues("X-Workspace-Id").Single());
        Assert.Contains("\"role\":\"user\"", post.Body);
        Assert.Contains("\"faradayMemoryId\":\"memory-1\"", post.Body);
    }

    [Fact]
    public async Task Relationships_below_the_confidence_cut_off_are_left_out()
    {
        var (extractor, fake, settings) = Create();
        settings.NamsConversationId = "conv-1";
        settings.MinRelationshipConfidence = 0.7;
        fake.Routes["POST /v1/conversations/conv-1/messages"] = () => """{"id":"msg-9","conversationId":"conv-1","role":"user","content":"x"}""";
        fake.Routes["GET /v1/conversations/conv-1/extraction-status"] = () => """{"messages":[{"id":"msg-9","status":"done"}]}""";
        fake.Routes["GET /v1/entities?"] = () => """{"entities":[{"id":"e-jim","name":"Jim","type":"Person"}]}""";
        fake.Routes["GET /v1/entities/e-jim/history"] = () => """{"entityId":"e-jim","mentions":[{"messageId":"msg-9"}]}""";
        fake.Routes["GET /v1/entities/e-jim?"] = () => """
            {"id":"e-jim","name":"Jim","type":"Person","relationships":[
              {"direction":"out","relationshipType":"WORKS_FOR","targetId":"e-dm","targetName":"Dunder Mifflin","targetType":"Organization","confidence":0.71},
              {"direction":"out","relationshipType":"RELATED_TO","predicate":"exposes","targetId":"e-aura","targetName":"Neo4j Aura","targetType":"SoftwareTool","confidence":0.69},
              {"direction":"out","relationshipType":"KNOWS","targetId":"e-ann","targetName":"Ann","targetType":"Person"}
            ]}
            """;

        var result = await extractor.ExtractAsync(new MemoryRecord("memory-1", "x", DateTimeOffset.Now, MemoryStatus.Processing));

        Assert.Equal(["KNOWS", "WORKS_FOR"], result.Relationships.Select(r => r.Type).Order());   // no rating: kept
        Assert.Equal(["Ann", "Dunder Mifflin", "Jim"], result.Entities.Select(e => e.Name).Order()); // Neo4j Aura only came via the weak edge
    }

    [Fact]
    public async Task An_extraction_error_and_an_http_error_are_reported()
    {
        var (extractor, fake, settings) = Create();
        settings.NamsConversationId = "conv-1";
        fake.Routes["POST /v1/conversations/conv-1/messages"] = () => """{"id":"msg-9"}""";
        fake.Routes["GET /v1/conversations/conv-1/extraction-status"] = () => """{"messages":[{"id":"msg-9","status":"error","error":"LLM down"}]}""";
        var memory = new MemoryRecord("memory-1", "x", DateTimeOffset.Now, MemoryStatus.Processing);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => extractor.ExtractAsync(memory));
        Assert.Contains("LLM down", ex.Message);

        settings.NamsConversationId = "conv-missing";
        var http = await Assert.ThrowsAsync<NamsException>(() => extractor.ExtractAsync(memory));
        Assert.Equal(HttpStatusCode.NotFound, http.StatusCode);
        Assert.Contains("no route", http.Message);
        Assert.False(http.IsTransient);
    }

    [Fact]
    public async Task Without_a_key_it_is_not_configured()
    {
        var settings = new FaradaySettings();
        var extractor = new NamsKnowledgeExtractor(new NamsClient(new FakeNams(), settings), settings);
        Assert.False(extractor.IsConfigured);
        await Assert.ThrowsAsync<NotConfiguredException>(() =>
            extractor.ExtractAsync(new MemoryRecord("m", "x", DateTimeOffset.Now, MemoryStatus.Pending)));
    }

    [Fact]
    public async Task Pull_imports_every_page_of_entities_with_their_relationships()
    {
        var settings = new FaradaySettings { NamsApiKey = "nams_test" };
        var fake = new FakeNams();
        var pages = 0;
        fake.Routes["GET /v1/entities?"] = () => ++pages == 1
            ? """{"entities":[{"id":"e-sara","name":"Sara","type":"Person"}],"next_cursor":"page2"}"""
            : """{"entities":[{"id":"e-cph","name":"Copenhagen","type":"Location"}],"next_cursor":""}""";
        fake.Routes["GET /v1/entities/e-sara?"] = () => """
            {"id":"e-sara","name":"Sara","relationships":[
              {"direction":"out","relationshipType":"VISITED","targetId":"e-cph","targetName":"Copenhagen","targetType":"Location","confidence":0.9},
              {"direction":"out","relationshipType":"RELATED_TO","predicate":"exposes","targetId":"e-x","targetName":"Weak","targetType":"Object","confidence":0.2}
            ]}
            """;
        fake.Routes["GET /v1/entities/e-cph?"] = () => """
            {"id":"e-cph","name":"Copenhagen","relationships":[
              {"direction":"in","relationshipType":"VISITED","targetId":"e-sara","targetName":"Sara","targetType":"Person","confidence":0.9}
            ]}
            """;
        using var store = Faraday.Infrastructure.Relate.RelateKnowledgeStore.OpenInMemory();
        var sync = new NamsGraphSync(new NamsClient(fake, settings), store, settings);

        Assert.Equal(2, await sync.PullAsync());

        Assert.Contains(fake.Requests, r => r.PathAndQuery.Contains("cursor=page2"));
        var facts = await store.GetFactsAsync();
        Assert.Equal(["Sara visited Copenhagen"], facts.Select(f => f.Sentence));   // seen from both ends, kept once; the weak one left out
        Assert.Null(await sync.PullIfStaleAsync(TimeSpan.FromMinutes(1)));        // just pulled
    }
}
