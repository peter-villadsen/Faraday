using Faraday.Core;
using Faraday.Infrastructure.AI;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Processing;
using Faraday.Infrastructure.Relate;
using Microsoft.Extensions.DependencyInjection;

namespace Faraday.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the local graph (a relate database in <paramref name="storeFolder"/>), the NAMS client,
    /// the extractors, the answer service and the background processor. <see cref="FaradaySettings"/>
    /// must be registered by the caller, which loads and saves it.
    /// </summary>
    public static IServiceCollection AddFaradayInfrastructure(this IServiceCollection services, string storeFolder)
    {
        services.AddSingleton(_ => RelateKnowledgeStore.Open(storeFolder));
        services.AddSingleton<IKnowledgeStore>(sp => sp.GetRequiredService<RelateKnowledgeStore>());

        services.AddHttpClient(NamsClient.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<NamsClient>();
        services.AddSingleton<NamsKnowledgeExtractor>();
        services.AddSingleton<NamsGraphSync>();

        services.AddSingleton<ChatClientProvider>();
        services.AddSingleton<OpenAITranscriber>();
        services.AddSingleton<CypherWriter>();
        services.AddSingleton<OpenAIKnowledgeExtractor>();
        services.AddSingleton<IKnowledgeExtractor, ActiveExtractor>();
        services.AddSingleton<IAnswerService, GraphAnswerService>();

        services.AddSingleton<MemoryProcessor>();
        return services;
    }
}
