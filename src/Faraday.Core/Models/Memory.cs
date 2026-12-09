namespace Faraday.Core.Models;

/// <summary>Where a memory is in its trip from "said" to "part of the graph".</summary>
public enum MemoryStatus
{
    /// <summary>Stored on the device, waiting to be extracted (also when offline).</summary>
    Pending,

    /// <summary>Being extracted right now.</summary>
    Processing,

    /// <summary>Extracted; its entities and relationships are in the local graph.</summary>
    Done,

    /// <summary>Extraction failed; <see cref="MemoryRecord.Error"/> says why. Can be retried.</summary>
    Failed,
}

/// <summary>One thing the user said or typed, as stored in the local graph.</summary>
/// <param name="Id">Stable application id (<c>memory-…</c>).</param>
/// <param name="Text">What the user said.</param>
/// <param name="Created">When it was captured; "yesterday" is relative to this.</param>
/// <param name="Engine">The extractor that processed it ("NAMS" or "OpenAI"), once processed.</param>
/// <param name="ExternalId">The NAMS message id, when NAMS processed it.</param>
/// <param name="EntityCount">How many entities the memory mentions in the local graph.</param>
public sealed record MemoryRecord(
    string Id,
    string Text,
    DateTimeOffset Created,
    MemoryStatus Status,
    string? Error = null,
    string? Engine = null,
    string? ExternalId = null,
    int EntityCount = 0);
