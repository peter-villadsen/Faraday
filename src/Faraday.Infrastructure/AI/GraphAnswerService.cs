using System.ComponentModel;
using System.Text;
using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Nams;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// Answers a question from the graph: picks the facts around the entities the question names
/// (or all facts, when it names none), adds what NAMS recalls when there is a NAMS key, and asks the
/// LLM to answer from those alone and say which facts it used.
/// </summary>
public sealed class GraphAnswerService(
    IKnowledgeStore store,
    ChatClientProvider chat,
    NamsClient nams,
    ILogger<GraphAnswerService>? logger = null) : IAnswerService
{
    private readonly ILogger _log = logger ?? NullLogger<GraphAnswerService>.Instance;

    internal const int MaxFacts = 150;

    public async Task<Answer> AskAsync(string question, CancellationToken ct = default)
    {
        question = question.Trim();
        if (question.Length == 0) throw new ArgumentException("Ask something.", nameof(question));

        var facts = await SelectFactsAsync(question, ct);
        var recalled = await RecallAsync(question, ct);

        if (facts.Count == 0 && recalled.Count == 0)
        {
            return new Answer("I don't know anything about that yet. Tell me something first.", [], []);
        }

        var context = new StringBuilder();
        context.AppendLine("Facts:");
        for (int i = 0; i < facts.Count; i++)
        {
            var f = facts[i];
            context.Append(i + 1).Append(". ").Append(f.Subject).Append(" (").Append(f.SubjectType).Append(") ")
                .Append(f.Relationship).Append(' ').Append(f.Object).Append(" (").Append(f.ObjectType).Append(')');
            if (f.When is not null) context.Append(" on ").Append(f.When);
            if (f.SourceMemory is not null) context.Append(" — from the note: \"").Append(f.SourceMemory).Append('"');
            context.AppendLine();
        }
        if (recalled.Count > 0)
        {
            context.AppendLine().AppendLine("Notes recalled by long-term memory:");
            foreach (var note in recalled) context.Append("- ").AppendLine(note);
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, $"""
                You are Faraday, the user's personal memory. Answer the user's question using only the
                facts and notes below, in one to three short, natural sentences: state what is known
                ("Copenhagen is in Denmark. Sara was at the Copenhagen .NET meetup."), and say "you" only
                where the user is part of it. Don't narrate the notes ("you have that…").
                The people named in the facts are other people, never the user: keep them as the subject
                ("Jim recommended …"). Only "I", "me" or "my" in a note refers to the user.
                If they don't contain the answer, say you don't know. Today is {DateTimeOffset.Now:yyyy-MM-dd}.
                List the numbers of the facts your answer rests on.

                {context}
                """),
            new(ChatRole.User, question),
        };

        // A few short sentences over listed facts: little reasoning needed, and the user is waiting.
        var options = new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } };
        var response = await chat.GetClient().GetResponseAsync<AnswerDto>(messages, options, cancellationToken: ct);
        if (!response.TryGetResult(out var dto) || string.IsNullOrWhiteSpace(dto?.Answer))
        {
            return new Answer(response.Text, facts, Ids(facts));
        }

        var used = (dto.FactNumbers ?? [])
            .Where(n => n >= 1 && n <= facts.Count)
            .Distinct()
            .Select(n => facts[n - 1])
            .ToList();
        return new Answer(dto.Answer.Trim(), used, Ids(used));
    }

    private static List<string> Ids(IEnumerable<Fact> facts) =>
        facts.SelectMany(f => new[] { f.SubjectId, f.ObjectId }).Distinct().ToList();

    /// <summary>Facts within two hops of any entity the question names; otherwise the newest facts.</summary>
    internal async Task<IReadOnlyList<Fact>> SelectFactsAsync(string question, CancellationToken ct)
    {
        var all = await store.FindEntitiesAsync("", 1000, ct);
        var named = all
            .Where(e => e.Name.Length >= 2 && question.Contains(e.Name, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Id)
            .ToList();

        var facts = named.Count > 0
            ? await store.GetFactsAroundAsync(named, hops: 2, ct)
            : await store.GetFactsAsync(MaxFacts, ct);
        return facts.Take(MaxFacts).ToList();
    }

    /// <summary>What NAMS's semantic search over past messages returns; nothing without a key or on error.</summary>
    private async Task<IReadOnlyList<string>> RecallAsync(string question, CancellationToken ct)
    {
        if (!nams.IsConfigured) return [];
        try
        {
            var result = await nams.SearchMessagesAsync(question, 5, ct);
            return (result.Messages ?? [])
                .Select(m => m.Content)
                .OfType<string>()
                .Where(c => c.Length > 0)
                .ToList();
        }
        catch (Exception ex) when (ex is NamsException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "NAMS recall failed; answering from the local graph only");
            return [];
        }
    }

    internal sealed class AnswerDto
    {
        public string? Answer { get; set; }

        [Description("The numbers of the facts the answer rests on")]
        public List<int>? FactNumbers { get; set; }
    }
}
