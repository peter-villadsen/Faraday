using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Nams;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// The extractor in use: NAMS when it has a key, otherwise the OpenAI stand-in. Chosen per memory,
/// so entering a NAMS key switches over without a restart.
/// </summary>
public sealed class ActiveExtractor(NamsKnowledgeExtractor nams, OpenAIKnowledgeExtractor openAI) : IKnowledgeExtractor
{
    private IKnowledgeExtractor? Current => nams.IsConfigured ? nams : openAI.IsConfigured ? openAI : null;

    public string Name => Current?.Name ?? "none";

    public bool IsConfigured => Current is not null;

    public Task<ExtractionResult> ExtractAsync(MemoryRecord memory, CancellationToken ct = default) =>
        Current?.ExtractAsync(memory, ct)
        ?? throw new NotConfiguredException("Enter a NAMS or an OpenAI API key under Settings to extract memories.");
}
