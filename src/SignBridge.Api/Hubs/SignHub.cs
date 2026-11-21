using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.Nlp;

namespace SignBridge.Api.Hubs;

/// <summary>
/// Real-time binary SignalR hub handling holistic frame echo (Etapa 2) and asynchronous
/// two-stage Via 1 sign recognition + NLP sentence refinement (Etapa 6).
/// </summary>
public sealed class SignHub : Hub
{
    private static readonly ConcurrentDictionary<string, long> ConnectionSequences = new();

    private static readonly Action<ILogger, string, Exception?> LogVia1RefinementFailed =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1001, nameof(LogVia1RefinementFailed)),
            "Asynchronous Via 1 sentence refinement failed for connection {ConnectionId}");

    private readonly Via1SessionCoordinator _via1Coordinator;
    private readonly IGlossToSentenceService _glossToSentence;
    private readonly IHubContext<SignHub> _hubContext;
    private readonly ILogger<SignHub> _logger;

    public SignHub(
        Via1SessionCoordinator via1Coordinator,
        IGlossToSentenceService glossToSentence,
        IHubContext<SignHub> hubContext,
        ILogger<SignHub> logger)
    {
        _via1Coordinator = via1Coordinator;
        _glossToSentence = glossToSentence;
        _hubContext = hubContext;
        _logger = logger;
    }

    public Task<HolisticEchoDto> EchoFrame(HolisticFramePayload frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        long sequence = ConnectionSequences.AddOrUpdate(
            Context.ConnectionId,
            1L,
            static (_, current) => current + 1L);

        var echo = new HolisticEchoDto
        {
            SessionId = frame.SessionId,
            ClientTimestampMs = frame.TimestampMs,
            ServerTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            FrameSequence = sequence,
            HasLeftHand = frame.LeftHandWorldLandmarks.Count >= 63,
            LeftHandWorldLandmarks = frame.LeftHandWorldLandmarks,
            FaceBlendshapes = frame.FaceBlendshapes,
        };

        return Task.FromResult(echo);
    }

    /// <summary>
    /// Feeds a streaming holistic frame into the per-connection <c>KineticActionSpotter</c>.
    /// Emits an immediate provisional gloss (<c>IsFinal = false</c>) and asynchronously refines it via NLP/LLM (<c>IsFinal = true</c>).
    /// </summary>
    public async Task<UnifiedTranslationResult?> StreamHolisticFrame(
        HolisticFramePayload frame,
        string? targetLanguage = "pt-BR")
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!_via1Coordinator.TryProcessFrame(
                Context.ConnectionId,
                frame,
                targetLanguage ?? "pt-BR",
                out Via1SegmentDispatch? dispatch)
            || dispatch is null)
        {
            return null;
        }

        await Clients.Caller
            .SendAsync("TranslationUpdate", dispatch.Provisional, Context.ConnectionAborted)
            .ConfigureAwait(false);

        string connectionId = Context.ConnectionId;
        _ = Task.Run(async () =>
        {
            try
            {
                GlossToSentenceResult refined = await _glossToSentence
                    .SynthesizeAsync(dispatch.RefinementRequest, CancellationToken.None)
                    .ConfigureAwait(false);

                UnifiedTranslationResult finalUpdate = dispatch.Provisional with
                {
                    RefinedSentence = refined.Sentence,
                    IsFinal = true,
                };

                await _hubContext.Clients.Client(connectionId)
                    .SendAsync("TranslationUpdate", finalUpdate, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown or aborted request.
            }
            catch (HttpRequestException ex)
            {
                LogVia1RefinementFailed(_logger, connectionId, ex);
            }
            catch (TimeoutException ex)
            {
                LogVia1RefinementFailed(_logger, connectionId, ex);
            }
            catch (InvalidOperationException ex)
            {
                LogVia1RefinementFailed(_logger, connectionId, ex);
            }
            catch (ArgumentException ex)
            {
                LogVia1RefinementFailed(_logger, connectionId, ex);
            }
        }, CancellationToken.None);

        return dispatch.Provisional;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        ConnectionSequences.TryRemove(Context.ConnectionId, out _);
        _via1Coordinator.RemoveConnection(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

