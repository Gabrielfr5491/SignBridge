using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Hubs;
using SignBridge.Core.Contracts;
using SignBridge.Nlp;

namespace SignBridge.Api.Via1;

public sealed record Via1RefinementWorkItem(
    string ConnectionId,
    long SequenceId,
    UnifiedTranslationResult Provisional,
    GlossToSentenceRequest RefinementRequest);

/// <summary>
/// Bounded <see cref="Channel{T}"/> background worker executing Stage-2 Via 1 sentence refinements
/// with per-connection cancellation on disconnect and monotonic <c>SequenceId</c> ordering.
/// </summary>
public sealed class Via1RefinementBackgroundService : BackgroundService
{
    private static readonly Action<ILogger, string, long, Exception?> LogRefinementFailed =
        LoggerMessage.Define<string, long>(
            LogLevel.Warning,
            new EventId(1002, nameof(LogRefinementFailed)),
            "Via 1 sentence refinement failed for connection {ConnectionId} (sequence {SequenceId}).");

    private readonly Channel<QueuedRefinementItem> _channel = Channel.CreateBounded<QueuedRefinementItem>(
        new BoundedChannelOptions(256)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });

    private readonly ConcurrentDictionary<string, ConnectionRefinementState> _connectionStates =
        new(StringComparer.Ordinal);

    private readonly IGlossToSentenceService _glossToSentence;
    private readonly IHubContext<SignHub> _hubContext;
    private readonly ILogger<Via1RefinementBackgroundService> _logger;

    public Via1RefinementBackgroundService(
        IGlossToSentenceService glossToSentence,
        IHubContext<SignHub> hubContext,
        ILogger<Via1RefinementBackgroundService> logger)
    {
        _glossToSentence = glossToSentence;
        _hubContext = hubContext;
        _logger = logger;
    }

    public void Enqueue(Via1RefinementWorkItem workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);

        ConnectionRefinementState state = _connectionStates.GetOrAdd(
            workItem.ConnectionId,
            static _ => new ConnectionRefinementState());

        CancellationToken itemToken;
        lock (state.SyncLock)
        {
            if (state.Disconnected)
            {
                return;
            }

            if (workItem.SequenceId < state.LatestSequenceId)
            {
                return;
            }

            state.LatestSequenceId = workItem.SequenceId;
            state.ActiveItemCts?.Cancel();
            state.ActiveItemCts?.Dispose();
            state.ActiveItemCts = new CancellationTokenSource();
            itemToken = state.ActiveItemCts.Token;
        }

        _channel.Writer.TryWrite(new QueuedRefinementItem(workItem, state, itemToken));
    }

    public void CancelConnection(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        if (_connectionStates.TryRemove(connectionId, out ConnectionRefinementState? state))
        {
            state.Dispose();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (QueuedRefinementItem queued in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await ProcessItemAsync(queued, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessItemAsync(QueuedRefinementItem queued, CancellationToken stoppingToken)
    {
        Via1RefinementWorkItem workItem = queued.WorkItem;
        ConnectionRefinementState state = queued.State;

        if (!state.IsCurrentSequence(workItem.SequenceId) || queued.ItemToken.IsCancellationRequested)
        {
            return;
        }

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            queued.ItemToken);

        try
        {
            GlossToSentenceResult refined = await _glossToSentence
                .SynthesizeAsync(workItem.RefinementRequest, linkedCts.Token)
                .ConfigureAwait(false);

            if (linkedCts.Token.IsCancellationRequested || !state.IsCurrentSequence(workItem.SequenceId))
            {
                return;
            }

            UnifiedTranslationResult finalUpdate = workItem.Provisional with
            {
                RefinedSentence = refined.RequiresReview ? null : refined.Sentence,
                IsLowConfidence = workItem.Provisional.IsLowConfidence || refined.RequiresReview,
                IsFinal = true,
            };

            await _hubContext.Clients.Client(workItem.ConnectionId)
                .SendAsync("TranslationUpdate", finalUpdate, linkedCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when superseded by a newer segment, disconnected client, or host shutdown.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogRefinementFailed(_logger, workItem.ConnectionId, workItem.SequenceId, ex);
        }
    }

    public override void Dispose()
    {
        foreach (ConnectionRefinementState state in _connectionStates.Values)
        {
            state.Dispose();
        }
        _connectionStates.Clear();
        base.Dispose();
    }

    private sealed record QueuedRefinementItem(
        Via1RefinementWorkItem WorkItem,
        ConnectionRefinementState State,
        CancellationToken ItemToken);

    private sealed class ConnectionRefinementState : IDisposable
    {
        public readonly object SyncLock = new();
        public long LatestSequenceId;
        public CancellationTokenSource? ActiveItemCts;
        public bool Disconnected;

        public bool IsCurrentSequence(long sequenceId)
        {
            lock (SyncLock)
            {
                return !Disconnected && sequenceId == LatestSequenceId;
            }
        }

        public void Dispose()
        {
            lock (SyncLock)
            {
                Disconnected = true;
                ActiveItemCts?.Cancel();
                ActiveItemCts?.Dispose();
                ActiveItemCts = null;
            }
        }
    }
}
