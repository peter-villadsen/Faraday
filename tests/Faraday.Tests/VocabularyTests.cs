using Faraday.Core.Models;

namespace Faraday.Tests;

public sealed class VocabularyTests
{
    [Theory]
    [InlineData("recommended", "RECOMMENDED")]
    [InlineData("works at", "WORKS_AT")]
    [InlineData("  Works--At!! ", "WORKS_AT")]
    [InlineData("présenté à", "PRESENTE_A")]
    [InlineData("123abc", "RELATED_TO")]
    [InlineData("", "RELATED_TO")]
    [InlineData(null, "RELATED_TO")]
    [InlineData("}]->(x) DETACH DELETE x //", "X_DETACH_DELETE_X")]
    public void Relationship_types_are_safe_to_interpolate(string? input, string expected) =>
        Assert.Equal(expected, RelationshipTypes.Normalize(input));

    [Theory]
    [InlineData("PERSON", "Person")]
    [InlineData("company", "Organization")]
    [InlineData("LOCATION", "Location")]
    [InlineData("conference", "Event")]
    [InlineData("technology", "Object")]
    [InlineData(null, "Object")]
    public void Entity_types_map_to_pole_plus_o(string? input, string expected) =>
        Assert.Equal(expected, EntityTypes.Normalize(input));

    [Fact]
    public void Local_keys_fold_case_and_spacing() =>
        Assert.Equal("person:jim smith", EntityTypes.LocalKey("PERSON", "  Jim   Smith "));
}

public class FactSentenceTests
{
    [Fact]
    public void Generic_relationship_reads_as_its_predicate()
    {
        var fact = new Faraday.Core.Models.Fact("a", "Scranton meetup", "Event", "RELATED_TO", "b", "Scranton", "Location", Predicate: "located_at");
        Assert.Equal("Scranton meetup located at Scranton", fact.Sentence);
    }

    [Fact]
    public void Specific_relationship_ignores_predicate()
    {
        var fact = new Faraday.Core.Models.Fact("a", "Jim", "Person", "WORKS_FOR", "b", "Dunder Mifflin", "Organization", Predicate: "employed_by");
        Assert.Equal("Jim works for Dunder Mifflin", fact.Sentence);
    }
}
