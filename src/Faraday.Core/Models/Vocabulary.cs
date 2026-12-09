using System.Globalization;
using System.Text;

namespace Faraday.Core.Models;

/// <summary>
/// Faraday's entity types: the POLE+O classification NAMS uses (Person, Object, Location, Event,
/// Organization). They double as node labels in the local graph, next to <c>:Entity</c>.
/// </summary>
public static class EntityTypes
{
    public const string Person = "Person";
    public const string Organization = "Organization";
    public const string Location = "Location";
    public const string Event = "Event";
    public const string Object = "Object";

    public static IReadOnlyList<string> All { get; } = [Person, Organization, Location, Event, Object];

    /// <summary>
    /// Maps any type name (NAMS's <c>PERSON</c>, an ontology type, an LLM's "company") to one of
    /// <see cref="All"/>. Anything unrecognised is an <see cref="Object"/>, as in POLE+O.
    /// </summary>
    public static string Normalize(string? type)
    {
        var t = (type ?? "").Trim().ToUpperInvariant();
        return t switch
        {
            "PERSON" or "PEOPLE" or "HUMAN" or "USER" or "CONTACT" => Person,
            "ORGANIZATION" or "ORGANISATION" or "ORG" or "COMPANY" or "TEAM" or "GROUP" or "INSTITUTION" => Organization,
            "LOCATION" or "PLACE" or "CITY" or "COUNTRY" or "ADDRESS" or "VENUE" => Location,
            "EVENT" or "MEETING" or "CONFERENCE" or "HACKATHON" or "APPOINTMENT" => Event,
            _ => Object,
        };
    }

    /// <summary>The key of an entity extracted on the device: its type and name, case-folded.</summary>
    public static string LocalKey(string type, string name) =>
        $"{Normalize(type).ToLowerInvariant()}:{string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant()}";
}

/// <summary>Relationship types are interpolated into Cypher, so they are normalised to a safe form.</summary>
public static class RelationshipTypes
{
    public const string Fallback = "RELATED_TO";
    private const int MaxLength = 48;

    /// <summary>
    /// "recommended" → <c>RECOMMENDED</c>, "works at" → <c>WORKS_AT</c>. The result only contains
    /// A–Z, 0–9 and underscores and starts with a letter; anything else becomes <see cref="Fallback"/>.
    /// </summary>
    public static string Normalize(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return Fallback;

        var sb = new StringBuilder(type.Length);
        bool underscore = false;
        foreach (var ch in type.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;   // é → e
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                sb.Append(char.ToUpperInvariant(ch));
                underscore = false;
            }
            else if (!underscore && sb.Length > 0)
            {
                sb.Append('_');
                underscore = true;
            }
        }

        var result = sb.ToString().TrimEnd('_');
        if (result.Length > MaxLength) result = result[..MaxLength].TrimEnd('_');
        return result.Length == 0 || !char.IsAsciiLetter(result[0]) ? Fallback : result;
    }

    /// <summary><c>WORKS_AT</c> → "works at", for reading a fact as a sentence.</summary>
    public static string ToPhrase(string type) => type.Replace('_', ' ').ToLowerInvariant();
}
