using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Faraday.Core;
using Faraday.Infrastructure.AI;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Relate;
using Xunit.Abstractions;

namespace Faraday.Tests;

/// <summary>
/// Throughput of the whole pipeline on real text: paragraphs of the Wikipedia article "Denmark" become
/// memories, NAMS extracts them, and the result is written into relate. Opt-in like the other live tests
/// (FARADAY_LIVE_TESTS=1 and NEO4J_NAMS_KEY). It writes to the NAMS workspace under its own user id
/// (faraday-throughput-…), so the app's graph is not touched.
///
/// FARADAY_THROUGHPUT_SNIPPETS (default 16) sets how many paragraphs; the first half runs one at a
/// time, as the app does, the second half FARADAY_THROUGHPUT_PARALLEL (default 4) at a time.
/// With OpenAIBearerToken set, it then asks <see cref="Questions"/> of the result.
/// </summary>
[Trait("Category", "Live")]
public sealed partial class LiveThroughputTests(ITestOutputHelper output)
{
    /// <summary>Asked after the import; the paragraphs they need are always among the snippets.</summary>
    public static readonly string[] Questions =
    [
        "What is the currency in Denmark, and tell me about any wars Denmark has been in.",
        "Which painters belonged to the Skagen artists' colony?",
        "What is the capital of Denmark?",
    ];

    private sealed record Item(int Chars, TimeSpan Nams, TimeSpan Relate, int Entities, int Facts, string? Error);

    [LiveNamsFact]
    public async Task Denmark_article_through_nams_into_relate()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("FARADAY_THROUGHPUT_SNIPPETS"), out var n) ? n : 16;
        var parallel = int.TryParse(Environment.GetEnvironmentVariable("FARADAY_THROUGHPUT_PARALLEL"), out var p) ? p : 4;
        var snippets = await DenmarkSnippetsAsync(count);

        var settings = new FaradaySettings
        {
            NamsApiKey = LiveNamsTests.Key!,
            NamsUserId = $"faraday-throughput-{DateTime.UtcNow:yyyyMMdd-HHmm}",
        };
        var timing = new TimingHandler { InnerHandler = new HttpClientHandler() };
        var client = new NamsClient(new Factory(timing), settings);
        var extractor = new NamsKnowledgeExtractor(client, settings) { ExtractionTimeout = TimeSpan.FromMinutes(3) };
        using var store = RelateKnowledgeStore.OpenInMemory();

        var half = snippets.Count / 2;
        var phases = new List<(string Name, int Parallel, List<Item> Items, TimeSpan Wall)>();
        foreach (var (name, texts, degree) in new[]
                 {
                     ("one at a time", snippets.Take(half).ToList(), 1),
                     ($"{parallel} at a time", snippets.Skip(half).ToList(), parallel),
                 })
        {
            var items = new ConcurrentBag<Item>();
            var wall = Stopwatch.StartNew();
            await Parallel.ForEachAsync(texts, new ParallelOptions { MaxDegreeOfParallelism = degree }, async (text, ct) =>
            {
                var memory = await store.AddMemoryAsync(text, DateTimeOffset.Now, ct);
                var nams = Stopwatch.StartNew();
                try
                {
                    var result = await extractor.ExtractAsync(memory, ct);
                    nams.Stop();
                    var relate = Stopwatch.StartNew();
                    await store.ApplyExtractionAsync(memory.Id, result, ct);
                    items.Add(new Item(text.Length, nams.Elapsed, relate.Elapsed, result.Entities.Count, result.Relationships.Count, null));
                }
                catch (Exception ex)
                {
                    items.Add(new Item(text.Length, nams.Elapsed, TimeSpan.Zero, 0, 0, ex.GetType().Name + ": " + ex.Message));
                }
            });
            phases.Add((name, degree, items.ToList(), wall.Elapsed));
        }

        Report(settings.NamsUserId, phases, timing, await store.GetCountsAsync(), await store.GetFactsAsync(25));

        settings.OpenAIApiKey = Environment.GetEnvironmentVariable("OpenAIBearerToken") ?? "";
        if (settings.HasOpenAI)
        {
            var answers = new GraphAnswerService(store, new ChatClientProvider(settings), client);
            foreach (var question in Questions)
            {
                var watch = Stopwatch.StartNew();
                var answer = await answers.AskAsync(question);
                output.WriteLine($"\nQ: {question}\nA ({watch.Elapsed.TotalSeconds:0.0} s, {answer.Facts.Count} facts used): {answer.Text}");
                foreach (var fact in answer.Facts.Take(8)) output.WriteLine("   · " + fact.Sentence);
            }
        }

        var all = phases.SelectMany(ph => ph.Items).ToList();
        Assert.True(all.Count(i => i.Error is null) >= all.Count * 0.8, "Fewer than 80% of the snippets were extracted.");
    }

    private void Report(string user, List<(string Name, int Parallel, List<Item> Items, TimeSpan Wall)> phases,
        TimingHandler timing, (long Memories, long Entities, long Facts) counts, IReadOnlyList<Core.Models.Fact> facts)
    {
        output.WriteLine($"NAMS user: {user}\n");
        output.WriteLine("| Phase | Memories | Failed | Wall time | Memories/min | Chars/s | Latency p50 / p95 / max | Entities / memory | Facts / memory | Relate write avg |");
        output.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (name, _, items, wall) in phases)
        {
            var ok = items.Where(i => i.Error is null).ToList();
            var latencies = ok.Select(i => i.Nams.TotalSeconds).Order().ToList();
            output.WriteLine($"| {name} | {items.Count} | {items.Count - ok.Count} | {wall.TotalSeconds:0.0} s | " +
                $"{ok.Count / wall.TotalMinutes:0.0} | {ok.Sum(i => i.Chars) / wall.TotalSeconds:0} | " +
                $"{Percentile(latencies, 0.5):0.0} / {Percentile(latencies, 0.95):0.0} / {latencies.LastOrDefault():0.0} s | " +
                $"{(ok.Count == 0 ? 0 : ok.Average(i => i.Entities)):0.0} | {(ok.Count == 0 ? 0 : ok.Average(i => i.Facts)):0.0} | " +
                $"{(ok.Count == 0 ? 0 : ok.Average(i => i.Relate.TotalMilliseconds)):0} ms |");
            foreach (var failed in items.Where(i => i.Error is not null)) output.WriteLine($"  failed: {failed.Error}");
        }

        output.WriteLine("\n| NAMS call | Calls | Total | Average |");
        output.WriteLine("|---|---|---|---|");
        foreach (var (call, (calls, total)) in timing.ByCall.OrderByDescending(kv => kv.Value.Total))
        {
            output.WriteLine($"| {call} | {calls} | {total.TotalSeconds:0.0} s | {total.TotalMilliseconds / calls:0} ms |");
        }

        output.WriteLine($"\nLocal graph: {counts.Memories} memories, {counts.Entities} entities, {counts.Facts} facts.");
        output.WriteLine("Newest facts:");
        foreach (var fact in facts) output.WriteLine("  " + fact.Sentence);
    }

    private static double Percentile(List<double> sorted, double q) =>
        sorted.Count == 0 ? 0 : sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(q * sorted.Count) - 1)];

    /// <summary>Evenly spaced prose paragraphs from the plain-text article, so every part of it is represented.</summary>
    private static async Task<List<string>> DenmarkSnippetsAsync(int count)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FaradayThroughputTest/1.0");
        var json = await http.GetStringAsync(
            "https://en.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&titles=Denmark&format=json&formatversion=2");
        var text = JsonDocument.Parse(json).RootElement.GetProperty("query").GetProperty("pages")[0].GetProperty("extract").GetString()!;

        var paragraphs = text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith('=') && line.Length is >= 300 and <= 1200)
            .ToList();
        Assert.True(paragraphs.Count >= count, $"Only {paragraphs.Count} usable paragraphs in the article.");
        // The paragraphs the questions need (currency, two about wars, the Skagen painters, the capital); the rest evenly spaced.
        var needed = paragraphs.Where(t => t.Contains("krone", StringComparison.OrdinalIgnoreCase)).Take(1)
            .Concat(paragraphs.Where(t => Regex.IsMatch(t, @"\bwars?\b", RegexOptions.IgnoreCase)).Take(2))
            .Concat(paragraphs.Where(t => t.Contains("Skagen") && Regex.IsMatch(t, "painter|artists", RegexOptions.IgnoreCase)).Take(1))
            .Concat(paragraphs.Where(t => t.Contains("Copenhagen") && t.Contains("capital", StringComparison.OrdinalIgnoreCase)).Take(1))
            .Distinct()
            .ToList();
        var rest = paragraphs.Except(needed).ToList();
        var step = rest.Count / (double)(count - needed.Count);
        return needed.Concat(Enumerable.Range(0, count - needed.Count).Select(i => rest[(int)(i * step)])).ToList();
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(60) };
    }

    /// <summary>Totals the time spent per kind of NAMS call ("GET entities/{id}/history").</summary>
    private sealed partial class TimingHandler : DelegatingHandler
    {
        public ConcurrentDictionary<string, (int Calls, TimeSpan Total)> ByCall { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var watch = Stopwatch.StartNew();
            var response = await base.SendAsync(request, ct);
            await response.Content.LoadIntoBufferAsync(ct);
            var call = $"{request.Method} {Id().Replace(request.RequestUri!.AbsolutePath.Replace("/v1/", ""), "{id}")}";
            ByCall.AddOrUpdate(call, (1, watch.Elapsed), (_, v) => (v.Calls + 1, v.Total + watch.Elapsed));
            return response;
        }

        [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
        private static partial Regex Id();
    }
}
