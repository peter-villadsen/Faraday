using Faraday.Core.Models;
using Faraday.Infrastructure.Relate;

namespace Faraday.Tests;

public sealed class RelateKnowledgeStoreTests : IDisposable
{
    private readonly RelateKnowledgeStore _store = RelateKnowledgeStore.OpenInMemory();

    public void Dispose() => _store.Dispose();

    private static ExtractionResult JimRecommendsAura(string engine = "Test") => new(
        [
            new ExtractedEntity("person:jim", "Jim", "PERSON"),
            new ExtractedEntity("object:neo4j aura", "Neo4j Aura", "technology", "Neo4j's cloud graph database"),
        ],
        [new ExtractedRelationship("person:jim", "object:neo4j aura", "recommended", "recommended", 0.9, "2026-12-07")],
        engine, "msg-1");

    [Fact]
    public async Task A_new_memory_is_pending()
    {
        var m = await _store.AddMemoryAsync("  Yesterday Jim recommended Neo4j Aura. ", DateTimeOffset.Now);

        Assert.Equal("Yesterday Jim recommended Neo4j Aura.", m.Text);
        var pending = Assert.Single(await _store.GetPendingMemoriesAsync());
        Assert.Equal(m.Id, pending.Id);
        Assert.Equal(MemoryStatus.Pending, pending.Status);
    }

    [Fact]
    public async Task Applying_an_extraction_builds_facts_and_marks_the_memory_done()
    {
        var m = await _store.AddMemoryAsync("Yesterday Jim recommended Neo4j Aura.", DateTimeOffset.Now);

        await _store.ApplyExtractionAsync(m.Id, JimRecommendsAura());

        var memory = Assert.Single(await _store.GetMemoriesAsync());
        Assert.Equal(MemoryStatus.Done, memory.Status);
        Assert.Equal("Test", memory.Engine);
        Assert.Equal("msg-1", memory.ExternalId);
        Assert.Equal(2, memory.EntityCount);
        Assert.Empty(await _store.GetPendingMemoriesAsync());

        var fact = Assert.Single(await _store.GetFactsAsync());
        Assert.Equal("Jim", fact.Subject);
        Assert.Equal(EntityTypes.Person, fact.SubjectType);
        Assert.Equal("RECOMMENDED", fact.Relationship);
        Assert.Equal("Neo4j Aura", fact.Object);
        Assert.Equal(EntityTypes.Object, fact.ObjectType);
        Assert.Equal("2026-12-07", fact.When);
        Assert.Equal("Yesterday Jim recommended Neo4j Aura.", fact.SourceMemory);
        Assert.Equal("Jim recommended Neo4j Aura (2026-12-07)", fact.Sentence);

        Assert.Single(await _store.GetFactsForMemoryAsync(m.Id));
    }

    [Fact]
    public async Task Applying_the_same_extraction_twice_changes_nothing()
    {
        var a = await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        var b = await _store.AddMemoryAsync("Jim really recommended Neo4j Aura.", DateTimeOffset.Now);

        await _store.ApplyExtractionAsync(a.Id, JimRecommendsAura());
        await _store.ApplyExtractionAsync(b.Id, JimRecommendsAura());

        var counts = await _store.GetCountsAsync();
        Assert.Equal((2L, 2L, 1L), counts);
        var jim = Assert.Single(await _store.FindEntitiesAsync("ji"));
        Assert.Equal(2, (await _store.GetMemoriesMentioningAsync(jim.Id)).Count);
    }

    [Fact]
    public async Task Entities_carry_their_type_as_a_label_and_snapshots_include_memories_on_request()
    {
        var m = await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m.Id, JimRecommendsAura());

        var graph = await _store.GetGraphAsync(includeMemories: false);
        Assert.Equal(2, graph.Nodes.Count);
        var edge = Assert.Single(graph.Edges);
        Assert.Equal("RECOMMENDED", edge.Type);
        var jimNode = graph.Nodes.Single(n => (string?)n.Properties["name"] == "Jim");
        Assert.Equal(EntityTypes.Person, jimNode.Labels[0]);
        Assert.Contains("Entity", jimNode.Labels);

        var withMemories = await _store.GetGraphAsync(includeMemories: true);
        Assert.Equal(3, withMemories.Nodes.Count);
        Assert.Equal(3, withMemories.Edges.Count);
    }

    [Fact]
    public async Task Neighbourhoods_and_facts_around_follow_entity_relationships_only()
    {
        var m = await _store.AddMemoryAsync("Jim recommended Neo4j Aura, which Ann maintains.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m.Id, new ExtractionResult(
            [
                new("person:jim", "Jim", EntityTypes.Person),
                new("object:neo4j aura", "Neo4j Aura", EntityTypes.Object),
                new("person:ann", "Ann", EntityTypes.Person),
            ],
            [
                new("person:jim", "object:neo4j aura", "RECOMMENDED"),
                new("person:ann", "object:neo4j aura", "maintains"),
            ],
            "Test"));
        var jim = (await _store.FindEntitiesAsync("Jim")).Single();

        Assert.Single(await _store.GetFactsAroundAsync([jim.Id], hops: 1));
        Assert.Equal(2, (await _store.GetFactsAroundAsync([jim.Id], hops: 2)).Count);

        var one = await _store.GetNeighbourhoodAsync(jim.Id, hops: 1, includeMemories: false);
        Assert.Equal(2, one.Nodes.Count);
        var two = await _store.GetNeighbourhoodAsync(jim.Id, hops: 2, includeMemories: false);
        Assert.Equal(3, two.Nodes.Count);
        Assert.Equal(2, two.Edges.Count);
    }

    [Fact]
    public async Task Failing_resetting_and_deleting_memories()
    {
        var m = await _store.AddMemoryAsync("Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.SetStatusAsync(m.Id, MemoryStatus.Processing);
        Assert.Equal(1, await _store.ResetInterruptedAsync());
        Assert.Single(await _store.GetPendingMemoriesAsync());

        await _store.SetStatusAsync(m.Id, MemoryStatus.Failed, "boom");
        var failed = Assert.Single(await _store.GetMemoriesAsync());
        Assert.Equal(MemoryStatus.Failed, failed.Status);
        Assert.Equal("boom", failed.Error);

        await _store.ApplyExtractionAsync(m.Id, JimRecommendsAura());
        Assert.Null(Assert.Single(await _store.GetMemoriesAsync()).Error);

        await _store.DeleteMemoryAsync(m.Id);
        Assert.Equal((0L, 0L, 0L), await _store.GetCountsAsync());
    }

    [Fact]
    public async Task Changed_is_raised_after_writes()
    {
        int changes = 0;
        _store.Changed += (_, _) => changes++;
        await _store.AddMemoryAsync("x", DateTimeOffset.Now);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Search_finds_names_mentioned_inside_a_question()
    {
        var m = await _store.AddMemoryAsync("Yesterday Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m.Id, JimRecommendsAura());

        Assert.Equal(["Neo4j Aura"], (await _store.FindEntitiesAsync("aura")).Select(e => e.Name));
        Assert.Equal(["Jim"], (await _store.FindEntitiesAsync("Tell me about jim")).Select(e => e.Name));
        Assert.Empty(await _store.FindEntitiesAsync("Tell me about Copenhagen"));
    }

    [Fact]
    public async Task Imported_entities_have_no_memory_and_survive_deleting_one()
    {
        var m = await _store.AddMemoryAsync("Yesterday Jim recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m.Id, JimRecommendsAura());
        await _store.ImportAsync(new ExtractionResult(
            [new ExtractedEntity("e-cph", "Copenhagen", "Location"), new ExtractedEntity("e-sara", "Sara", "Person")],
            [new ExtractedRelationship("e-sara", "e-cph", "VISITED")], "NAMS"));

        var sara = Assert.Single(await _store.FindEntitiesAsync("Sara"));
        Assert.Equal(EntityTypes.Person, sara.Type);
        var fact = Assert.Single(await _store.GetFactsAroundAsync([sara.Id]));
        Assert.Equal("Sara visited Copenhagen", fact.Sentence);
        Assert.Null(fact.SourceMemory);

        await _store.DeleteMemoryAsync(m.Id);
        Assert.Equal(["Copenhagen", "Sara"], (await _store.FindEntitiesAsync("")).Select(e => e.Name).Order());
    }
}
