using System.Net.Http;
using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Nams;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Faraday.Infrastructure.Processing;

/// <summary>
/// Works through the outbox: every Pending memory is extracted and merged into the local graph, one
/// at a time, in the background. Network trouble leaves a memory Pending and retries later with a
/// growing delay; any other failure marks it Failed with the reason, for the user to retry.
/// </summary>
public sealed class MemoryProcessor(
    IKnowledgeStore store,
    IKnowledgeExtractor extractor,
    ILogger<MemoryProcessor>? logger = null) : IAsyncDisposable
{
    private readonly ILogger _log = logger ?? NullLogger<MemoryProcessor>.Instance;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    internal TimeSpan MinRetryDelay { get; init; } = TimeSpan.FromSeconds(5);
    internal TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Raised when the processor goes idle or offline, for the status line.</summary>
    public event EventHandler<string>? StatusChanged;

    public string Status { get; private set; } = "Idle";

    /// <summary>Starts the background loop, once; also puts interrupted memories back in the queue.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>Wakes the loop: call after capturing, retrying or entering a key.</summary>
    public void Signal()
    {
        if (_signal.CurrentCount == 0) _signal.Release();
    }

    public async Task RetryAsync(string memoryId)
    {
        await store.SetStatusAsync(memoryId, MemoryStatus.Pending);
        Signal();
    }

    private void SetStatus(string status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await store.ResetInterruptedAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogError(ex, "Could not reset interrupted memories");
        }

        var delay = MinRetryDelay;
        while (!ct.IsCancellationRequested)
        {
            bool offline = false;
            try
            {
                offline = !await ProcessPendingAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Memory processing loop failed");
                offline = true;
            }

            if (offline)
            {
                SetStatus($"Offline — retrying in {delay.TotalSeconds:0} s");
                try { await _signal.WaitAsync(delay, ct); } catch (OperationCanceledException) { return; }
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRetryDelay.Ticks));
            }
            else
            {
                delay = MinRetryDelay;
                SetStatus("Idle");
                try { await _signal.WaitAsync(ct); } catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>
    /// Processes every pending memory. Returns false when it stopped because the network or the
    /// service is unavailable, so the caller retries later.
    /// </summary>
    internal async Task<bool> ProcessPendingAsync(CancellationToken ct)
    {
        while (true)
        {
            var pending = await store.GetPendingMemoriesAsync(ct);
            if (pending.Count == 0) return true;
            if (!extractor.IsConfigured)
            {
                SetStatus("Waiting for an API key (Settings)");
                return true;   // nothing to retry until a key arrives, which signals
            }

            foreach (var memory in pending)
            {
                if (!await ProcessAsync(memory, ct)) return false;
            }
        }
    }

    /// <summary>Returns false when the memory was left Pending because of a transient failure.</summary>
    private async Task<bool> ProcessAsync(MemoryRecord memory, CancellationToken ct)
    {
        SetStatus($"Extracting with {extractor.Name}…");
        await store.SetStatusAsync(memory.Id, MemoryStatus.Processing, null, ct);
        try
        {
            var result = await extractor.ExtractAsync(memory, ct);
            await store.ApplyExtractionAsync(memory.Id, result, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await store.SetStatusAsync(memory.Id, MemoryStatus.Pending, null, CancellationToken.None);
            throw;
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            _log.LogWarning(ex, "Memory {Id} stays pending", memory.Id);
            await store.SetStatusAsync(memory.Id, MemoryStatus.Pending, Describe(ex), ct);
            return false;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Memory {Id} failed", memory.Id);
            await store.SetStatusAsync(memory.Id, MemoryStatus.Failed, Describe(ex), ct);
            return true;
        }
    }

    internal static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException => true,
        TaskCanceledException => true,   // HttpClient timeout
        NamsException nams => nams.IsTransient,
        // 429 is a rate limit, except when the account is out of credit: waiting won't fix that.
        System.ClientModel.ClientResultException openAI =>
            (openAI.Status is 0 or 408 or >= 500 || openAI.Status == 429 && !IsOutOfCredit(openAI)),
        _ => false,
    };

    internal static bool IsOutOfCredit(System.ClientModel.ClientResultException ex) =>
        ex.Message.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase);

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException => "No connection: will retry.",
        System.ClientModel.ClientResultException openAI when IsOutOfCredit(openAI) =>
            "The OpenAI account is out of credit (insufficient_quota). Top it up, then Retry.",
        _ => ex.Message,
    };

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_loop is not null)
        {
            try { await _loop; } catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }
}
