using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;

namespace SignBridge.Api.Hubs;

/// <summary>
/// Real-time binary SignalR hub handling holistic frame echo (Etapa 2), lightweight RTT <c>Ping</c>,
/// and asynchronous two-stage Via 1 sign recognition + bounded NLP sentence refinement (Etapa 6).
/// </summary>
public sealed class SignHub : Hub
{
    private static readonly ConcurrentDictionary<string, long> ConnectionSequences = new();

    private readonly Via1SessionCoordinator _via1Coordinator;
    private readonly Via1RefinementBackgroundService _refinementWorker;

    public SignHub(
        Via1SessionCoordinator via1Coordinator,
        Via1RefinementBackgroundService refinementWorker)
    {
        _via1Coordinator = via1Coordinator;
        _refinementWorker = refinementWorker;
    }

    public Task<long> Ping(long clientTimestampMs)
    {
        _ = clientTimestampMs;
        return Task.FromResult(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public Task<HolisticEchoDto> EchoFrame(HolisticFramePayload frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!HolisticFrameValidator.TryValidate(frame, out string? error))
        {
            throw new HubException(error ?? "Invalid holistic frame payload.");
        }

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
    /// Emits an immediate provisional gloss (<c>IsFinal = false</c>) and enqueues bounded async refinement (<c>IsFinal = true</c>).
    /// Libras sentences read by the continuous model are already final and are sent once.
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
                out Via1SegmentDispatch? dispatch,
                out Via1CameraRecognitionStatus? statusChange))
        {
            if (statusChange is not null)
            {
                await Clients.Caller
                    .SendAsync("CameraStatusUpdate", statusChange, Context.ConnectionAborted)
                    .ConfigureAwait(false);
            }

            return null;
        }

        if (statusChange is not null)
        {
            await Clients.Caller
                .SendAsync("CameraStatusUpdate", statusChange, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }

        if (dispatch is null)
        {
            return null;
        }

        await Clients.Caller
            .SendAsync("TranslationUpdate", dispatch.Provisional, Context.ConnectionAborted)
            .ConfigureAwait(false);

        if (dispatch.Provisional.IsFinal)
        {
            return dispatch.Provisional;
        }

        _refinementWorker.Enqueue(new Via1RefinementWorkItem(
            ConnectionId: Context.ConnectionId,
            SequenceId: dispatch.SequenceId,
            Provisional: dispatch.Provisional,
            RefinementRequest: dispatch.RefinementRequest));

        return dispatch.Provisional;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        ConnectionSequences.TryRemove(Context.ConnectionId, out _);
        _via1Coordinator.RemoveConnection(Context.ConnectionId);
        _refinementWorker.CancelConnection(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
