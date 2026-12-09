using Faraday.Core.Models;
using Faraday.Infrastructure.Relate;
using Relate.Net;

namespace Faraday.Tests;

/// <summary>The Graph tab's Cypher: example queries, read-only enforcement and error reports, on a real relate database.</summary>
public sealed class CypherConsoleTests : IAsyncLifetime
{
    private readonly RelateKnowledgeStore _store = RelateKnowledgeStore.OpenInMemory();

    public async Task InitializeAsync()
    {
        var m1 = await _store.AddMemoryAsync("Sara from Neo4j showed relate at the Copenhagen .NET meetup.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m1.Id, new ExtractionResult(
            [
                new ExtractedEntity("person:sara", "Sara", "PERSON"),
                new ExtractedEntity("organization:neo4j", "Neo4j", "ORGANIZATION"),
                new ExtractedEntity("event:meetup", "Copenhagen .NET meetup", "EVENT"),
                new ExtractedEntity("location:copenhagen", "Copenhagen", "LOCATION"),
            ],
            [
                new ExtractedRelationship("person:sara", "organization:neo4j", "WORKS_AT", "works at", 0.95),
                new ExtractedRelationship("person:sara", "event:meetup", "PARTICIPATED_IN", "participated in", 0.8),
                new ExtractedRelationship("event:meetup", "location:copenhagen", "LOCATED_AT", "located at", 0.9),
            ], "Test", "msg-1"));

        var m2 = await _store.AddMemoryAsync("Jim's wife Ann recommended Neo4j Aura.", DateTimeOffset.Now);
        await _store.ApplyExtractionAsync(m2.Id, new ExtractionResult(
            [
                new ExtractedEntity("person:jim", "Jim", "PERSON"),
                new ExtractedEntity("person:ann", "Ann", "PERSON"),
                new ExtractedEntity("object:aura", "Neo4j Aura", "OBJECT"),
                new ExtractedEntity("organization:neo4j", "Neo4j", "ORGANIZATION"),
            ],
            [
                new ExtractedRelationship("person:ann", "person:jim", "MARRIED_TO", "married to", 0.9),
                new ExtractedRelationship("person:ann", "object:aura", "RECOMMENDED", "recommended", 0.75),
                new ExtractedRelationship("object:aura", "organization:neo4j", "MADE_BY", "made by", 0.85),
            ], "Test", "msg-2"));
    }

    public Task DisposeAsync()
    {
        _store.Dispose();
        return Task.CompletedTask;
    }

    public static TheoryData<string> Examples()
    {
        var data = new TheoryData<string>();
        foreach (var (title, _) in CypherExamples.All.Where(e => !e.Title.StartsWith("A mistake"))) data.Add(title);
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public async Task Every_example_query_runs_and_returns_something(string title)
    {
        var cypher = CypherExamples.All.Single(e => e.Title == title).Cypher;

        var result = await _store.RunCypherAsync(cypher);

        Assert.NotEmpty(result.Rows);
        Assert.Equal(title.EndsWith("(table)"), result.IsTable);
    }

    [Fact]
    public async Task Everything_draws_entities_and_facts()
    {
        var result = await _store.RunCypherAsync(CypherExamples.Everything);

        Assert.Equal(7, result.Graph.Nodes.Count);
        Assert.Equal(6, result.Graph.Edges.Count);
        Assert.All(result.Graph.Nodes, n => Assert.Contains("Entity", n.Labels));
    }

    [Fact]
    public async Task Around_a_name_draws_its_neighbourhood()
    {
        var result = await _store.RunCypherAsync(CypherExamples.Around("Person", "Sara"));

        var names = result.Graph.Nodes.Select(n => n.Properties["name"]).ToHashSet();
        Assert.Contains("Copenhagen", names);   // two steps away
        Assert.Contains("Neo4j Aura", names);   // via Neo4j
        Assert.DoesNotContain("Jim", names);    // three steps away
    }

    [Fact]
    public async Task A_name_with_a_quote_is_escaped()
    {
        var result = await _store.RunCypherAsync(CypherExamples.Around("Person", "O'Brien"));

        Assert.Empty(result.Rows);
    }

    [Fact]
    public async Task A_returned_relationship_brings_its_nodes()
    {
        var result = await _store.RunCypherAsync("MATCH ()-[r:WORKS_AT]->() RETURN r");

        Assert.Single(result.Graph.Edges);
        Assert.Equal(2, result.Graph.Nodes.Count);
    }

    [Theory]
    [InlineData("CREATE (:Person {name: 'Eve'})")]
    [InlineData("MATCH (p:Person {name: 'Jim'}) SET p.name = 'James'")]
    [InlineData("MATCH (p:Person {name: 'Jim'}) DETACH DELETE p")]
    [InlineData("MERGE (:Person {name: 'Jim'})")]
    public async Task Queries_that_would_change_the_graph_are_refused_and_change_nothing(string cypher)
    {
        await Assert.ThrowsAsync<ReadOnlyQueryException>(() => _store.RunCypherAsync(cypher));

        var people = await _store.RunCypherAsync("MATCH (p:Person) RETURN p.name AS name ORDER BY name");
        Assert.Equal(["Ann", "Jim", "Sara"], people.Rows.Select(r => r[0]));
    }

    [Fact]
    public async Task A_syntax_error_comes_back_as_relates_report()
    {
        var mistake = CypherExamples.All.Single(e => e.Title.StartsWith("A mistake")).Cypher;

        var ex = await Assert.ThrowsAsync<RelateException>(() => _store.RunCypherAsync(mistake));

        Assert.Contains("^", ex.Message);
        Assert.Contains("RETURN p", ex.Message);
    }

    [Fact]
    public async Task The_schema_names_kinds_names_and_relationship_types()
    {
        var schema = await _store.DescribeSchemaAsync();

        Assert.Contains("Person (3): Sara", schema);
        Assert.Contains("Sara", schema);
        Assert.Contains("WORKS_AT (1)", schema);
    }
}
