namespace Faraday.Infrastructure.Relate;

/// <summary>The Graph tab's example queries, and the queries behind its buttons.</summary>
public static class CypherExamples
{
    public const string Everything = """
        MATCH (e:Entity)
        OPTIONAL MATCH (e)-[r]->(f:Entity)
        RETURN e, r, f
        LIMIT 500
        """;

    public static readonly IReadOnlyList<(string Title, string Cypher)> All =
    [
        ("Everything", Everything),
        ("The best-connected person and their world", """
            MATCH (p:Person)
            WITH p ORDER BY COUNT { (p)--(:Entity) } DESC LIMIT 1
            MATCH path = (p)-[*1..2]-(:Entity)
            WHERE all(n IN nodes(path) WHERE n:Entity)
            RETURN path
            """),
        ("Best connected (table)", """
            MATCH (e:Entity)
            RETURN e.name AS name, e.type AS kind, COUNT { (e)--(:Entity) } AS connections
            ORDER BY connections DESC LIMIT 10
            """),
        ("People and their organizations", """
            MATCH path = (:Person)--(:Organization)
            RETURN path
            """),
        ("Events and where they happened", """
            MATCH path = (:Event)--(:Location)
            RETURN path
            """),
        ("Memories and what they mention", """
            MATCH path = (:Memory)-[:MENTIONS]->(:Entity)
            RETURN path
            LIMIT 200
            """),
        ("How are the two best-connected people linked?", """
            MATCH (p:Person)
            WITH p ORDER BY COUNT { (p)--(:Entity) } DESC LIMIT 2
            WITH collect(p) AS two WHERE size(two) = 2
            WITH two[0] AS a, two[1] AS b
            MATCH path = shortestPath((a)-[*..8]-(b))
            RETURN path
            """),
        ("Least confident facts (table)", """
            MATCH (a:Entity)-[r]->(b:Entity)
            WHERE r.confidence IS NOT NULL
            RETURN a.name AS from, coalesce(r.predicate, type(r)) AS fact, b.name AS to, r.confidence AS confidence
            ORDER BY confidence LIMIT 10
            """),
        ("What kinds of things you remember (table)", """
            MATCH (e:Entity)
            RETURN e.type AS kind, count(*) AS entities
            ORDER BY entities DESC
            """),
        ("A mistake, to see the error report", """
            MATCH (p:Person
            RETURN p
            """),
    ];

    /// <summary>An entity and everything within two steps of it.</summary>
    public static string Around(string label, string name) => $$"""
        MATCH path = (e:{{label}} {name: {{Quote(name)}}})-[*1..2]-(:Entity)
        WHERE all(n IN nodes(path) WHERE n:Entity)
        RETURN path
        """;

    /// <summary>
    /// A Cypher string literal. relate has no escapes inside strings, so it is quoted with the quote character the
    /// text doesn't contain (a name with both loses its double quotes).
    /// </summary>
    public static string Quote(string s) =>
        !s.Contains('\'') ? $"'{s}'" : $"\"{s.Replace("\"", "")}\"";
}
