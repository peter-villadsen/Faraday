using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Processing;
using Faraday.Infrastructure.Relate;

namespace Faraday.Tests;

public sealed class MemoryProcessorTests : IDisposable
{
    private readonly RelateKnowledgeStore _store = RelateKnowledgeStore.OpenInMemory();

    public void Dispose() => _store.Dispose();

    private sealed class FakeExtractor(Func<MemoryRecord, ExtractionResult> extract) : IKnowledgeExtractor
    {
        public string Name => "Fake";
        public bool IsConfigured { get; set; } = true;
        public int Calls { get; private set; }

        public Task<ExtractionResult> ExtractAsync(MemoryRecord memory, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(extract(memory));
        }
    }

    private static ExtractionResult Jim(MemoryRecord m) => new(
        [new("person:jim", "Jim", EntityTypes.Person), new("object:neo4j aura", "Neo4j Aura", EntityTypes.Object)],
        [new("person:jim", "object:neo4j aura", "RECOMMENDED")], "Fake");

    [Fact]
    public async Task Pending_memories_are_extracted_into_the_graph()
    {
        await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.AddMemoryAsync("Jim recommended Neo4j Aura again.", DateTimeOffset.Now);
        var extractor = new FakeExtractor(Jim);
        await using var processor = new MemoryProcessor(_store, extractor);

        Assert.True(await processor.ProcessPendingAsync(CancellationToken.None));

        Assert.Equal(2, extractor.Calls);
        Assert.All(await _store.GetMemoriesAsync(), m => Assert.Equal(MemoryStatus.Done, m.Status));
        Assert.Single(await _store.GetFactsAsync());
    }

    [Fact]
    public async Task Network_trouble_leaves_the_memory_pending_and_other_errors_fail_it()
    {
        var m = await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await using var offline = new MemoryProcessor(_store, new FakeExtractor(_ => throw new HttpRequestException("no network")));

        Assert.False(await offline.ProcessPendingAsync(CancellationToken.None));
        var pending = Assert.Single(await _store.GetPendingMemoriesAsync());
        Assert.Equal("No connection: will retry.", pending.Error);

        await using var broken = new MemoryProcessor(_store, new FakeExtractor(_ => throw new InvalidOperationException("bad reply")));
        Assert.True(await broken.ProcessPendingAsync(CancellationToken.None));
        var failed = Assert.Single(await _store.GetMemoriesAsync());
        Assert.Equal((MemoryStatus.Failed, "bad reply"), (failed.Status, failed.Error));

        await using var fixedUp = new MemoryProcessor(_store, new FakeExtractor(Jim));
        await fixedUp.RetryAsync(m.Id);
        Assert.True(await fixedUp.ProcessPendingAsync(CancellationToken.None));
        Assert.Equal(MemoryStatus.Done, Assert.Single(await _store.GetMemoriesAsync()).Status);
    }

    [Fact]
    public async Task Without_a_key_memories_wait()
    {
        await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        var extractor = new FakeExtractor(Jim) { IsConfigured = false };
        await using var processor = new MemoryProcessor(_store, extractor);

        Assert.True(await processor.ProcessPendingAsync(CancellationToken.None));
        Assert.Equal(0, extractor.Calls);
        Assert.Single(await _store.GetPendingMemoriesAsync());
    }

    [Fact]
    public async Task The_background_loop_processes_what_is_captured()
    {
        await using var processor = new MemoryProcessor(_store, new FakeExtractor(Jim));
        processor.Start();
        await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        processor.Signal();

        for (int i = 0; i < 100 && (await _store.GetMemoriesAsync())[0].Status != MemoryStatus.Done; i++)
        {
            await Task.Delay(20);
        }
        Assert.Equal(MemoryStatus.Done, (await _store.GetMemoriesAsync())[0].Status);
    }
}

public sealed class TransientErrorTests
{
    private static System.ClientModel.ClientResultException OpenAIError(int status, string message) =>
        new(message, new FakeResponse(status));

    private sealed class FakeResponse(int status) : System.ClientModel.Primitives.PipelineResponse
    {
        public override int Status => status;
        public override string ReasonPhrase => "";
        public override Stream? ContentStream { get; set; }
        public override BinaryData Content => BinaryData.FromString("");
        protected override System.ClientModel.Primitives.PipelineResponseHeaders HeadersCore => throw new NotSupportedException();
        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => Content;
        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => new(Content);
        public override void Dispose() { }
    }

    [Fact]
    public void Rate_limits_retry_but_an_empty_account_does_not()
    {
        Assert.True(MemoryProcessor.IsTransient(OpenAIError(429, "HTTP 429 (rate_limit_exceeded)")));
        Assert.False(MemoryProcessor.IsTransient(OpenAIError(429, "HTTP 429 (insufficient_quota: credit_balance_exhausted)")));
        Assert.True(MemoryProcessor.IsTransient(OpenAIError(503, "unavailable")));
        Assert.False(MemoryProcessor.IsTransient(OpenAIError(401, "bad key")));
        Assert.True(MemoryProcessor.IsTransient(new HttpRequestException("offline")));
    }
}
