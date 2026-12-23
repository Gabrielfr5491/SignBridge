using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Room;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;

namespace SignBridge.Api.Hubs;

/// <summary>
/// SignalR + MessagePack bilingual call room hub (Via 3): WebRTC signaling (Offer/Answer/ICE),
/// 30 FPS holistic streaming (<see cref="BilingualRoomCoordinator"/>), zero-LLM LIBRAS ↔ ASL translation,
/// live 52 facial blendshape relay, and clinical communication-support alerts.
/// </summary>
public sealed class BilingualSignRoomHub : SignReadingHub
{
    // Hubs are transient. Bound the number of gates even when room names are user-supplied.
    private static readonly SemaphoreSlim[] ParticipantGates = Enumerable.Range(0, 128)
        .Select(static _ => new SemaphoreSlim(1, 1))
        .ToArray();

    private readonly BilingualRoomCoordinator _coordinator;

    public BilingualSignRoomHub(BilingualRoomCoordinator coordinator, Via1SessionCoordinator reading)
        : base(reading)
    {
        _coordinator = coordinator;
    }

    public async Task<RoomJoinedDto> JoinRoom(string roomId, string displayName, string locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        string safeRoomId = roomId.Trim();
        RoomJoinedDto joined;
        try
        {
            joined = _coordinator.JoinRoom(safeRoomId, Context.ConnectionId, displayName, locale);
        }
        catch (InvalidOperationException ex)
        {
            throw new HubException(ex.Message);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, safeRoomId, Context.ConnectionAborted).ConfigureAwait(false);

        await PublishParticipantsAsync(safeRoomId).ConfigureAwait(false);

        return joined;
    }

    public async Task UpdateLocale(string roomId, string locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        string safeRoomId = roomId.Trim();
        _coordinator.UpdateLocale(safeRoomId, Context.ConnectionId, locale);
        await PublishParticipantsAsync(safeRoomId).ConfigureAwait(false);
    }

    public Task SendOffer(string roomId, string? targetConnectionId, string payloadJson)
    {
        return RelayWebRtcSignalAsync(roomId, targetConnectionId, "offer", payloadJson);
    }

    public Task SendAnswer(string roomId, string? targetConnectionId, string payloadJson)
    {
        return RelayWebRtcSignalAsync(roomId, targetConnectionId, "answer", payloadJson);
    }

    public Task SendIceCandidate(string roomId, string? targetConnectionId, string payloadJson)
    {
        return RelayWebRtcSignalAsync(roomId, targetConnectionId, "ice-candidate", payloadJson);
    }

    /// <summary>
    /// Relays only 52 numerical ARKit blendshape coefficients to peers in the room (ADR 0005: never face video).
    /// </summary>
    public Task SendLiveBlendshapes(string roomId, IReadOnlyList<float> faceBlendshapes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        string safeRoomId = roomId.Trim();

        var dto = new LiveBlendshapesRelayDto
        {
            RoomId = safeRoomId,
            SenderId = Context.ConnectionId,
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            FaceBlendshapes = BilingualRoomCoordinator.SanitizeBlendshapes(faceBlendshapes),
        };

        return Clients.OthersInGroup(safeRoomId)
            .SendAsync("ReceiveLiveBlendshapes", dto, Context.ConnectionAborted);
    }

    /// <summary>
    /// Translates an explicit signed concept directly through the Semantic Pivot (no LLM) and dispatches avatar commands.
    /// </summary>
    public async Task SendConceptSign(DirectConceptSignRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<RoomPeerCommandDispatch> dispatches = await _coordinator
            .TranslateDirectConceptAsync(Context.ConnectionId, request, Context.ConnectionAborted)
            .ConfigureAwait(false);

        foreach (RoomPeerCommandDispatch dispatch in dispatches)
        {
            await Clients.Client(dispatch.TargetConnectionId)
                .SendAsync("ReceiveAvatarCommand", dispatch.Command, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Processes a 30 FPS holistic stream frame: relays live blendshapes, emits translated avatar commands per peer,
    /// and broadcasts clinical communication-support alerts when hand-to-body pain collision is detected.
    /// What is read from Libras goes back to the person who signed, who sends it with <see cref="SendRoomMessage"/>.
    /// </summary>
    public async Task StreamRoomFrame(string roomId, HolisticFramePayload frame)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(frame);

        string safeRoomId = roomId.Trim();
        RoomFrameDispatch? result = await _coordinator
            .ProcessHolisticFrameAsync(safeRoomId, Context.ConnectionId, frame, Context.ConnectionAborted)
            .ConfigureAwait(false);

        if (result is null)
        {
            return;
        }

        await Clients.OthersInGroup(safeRoomId)
            .SendAsync("ReceiveLiveBlendshapes", result.LiveBlendshapes, Context.ConnectionAborted)
            .ConfigureAwait(false);

        foreach (RoomPeerCommandDispatch cmd in result.AvatarCommands)
        {
            await Clients.Client(cmd.TargetConnectionId)
                .SendAsync("ReceiveAvatarCommand", cmd.Command, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }

        if (result.Status is not null)
        {
            await Clients.Caller
                .SendAsync("CameraStatusUpdate", result.Status, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }

        if (result.Sentence is not null)
        {
            await Clients.Caller
                .SendAsync("TranslationUpdate", result.Sentence, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }

        if (result.TriageAlert is not null)
        {
            await Clients.Group(safeRoomId)
                .SendAsync("ReceiveTriageAlert", result.TriageAlert, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Broadcasts a text chat message or visual turn-taking shortcut cue (<c>"Pode repetir?"</c>, <c>"Mais devagar"</c>, <c>"Não entendi"</c>)
    /// with explicit speaker attribution so communication stays functional even when translation is degraded.
    /// A <c>signed</c> message is what the camera read and a <c>spoken</c> one is what the browser heard,
    /// and the other person is told so.
    /// </summary>
    public async Task SendRoomMessage(string roomId, string text, string? kind = "chat")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        string safeRoomId = RequireParticipant(roomId);
        string safeText = text.Trim();
        if (safeText.Length > 500)
        {
            safeText = safeText[..500];
        }

        (string normalizedKind, string originLabel) = kind?.ToLowerInvariant() switch
        {
            "quick-cue" => ("quick-cue", "Original"),
            "signed" => ("signed", "Tradução automática"),
            "spoken" => ("spoken", "Transcrição automática"),
            _ => ("chat", "Original"),
        };
        string senderName = _coordinator.GetParticipantDisplayName(safeRoomId, Context.ConnectionId);

        var message = new RoomChatMessageDto
        {
            MessageId = Guid.NewGuid().ToString("N"),
            RoomId = safeRoomId,
            SenderId = Context.ConnectionId,
            SenderName = senderName,
            Text = safeText,
            Kind = normalizedKind,
            OriginLabel = originLabel,
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        await Clients.Group(safeRoomId)
            .SendAsync("ReceiveRoomMessage", message, Context.ConnectionAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Tells whoever wrote a message what the avatar on this device did with it, so that they know when to go on.
    /// </summary>
    public Task ReportSigning(string roomId, string messageId, string state)
    {
        string safeRoomId = RequireParticipant(roomId);
        if (!Guid.TryParseExact(messageId, "N", out _) || state is not ("signing" or "signed" or "text-only"))
        {
            throw new HubException("Aviso desconhecido.");
        }

        return Clients.OthersInGroup(safeRoomId)
            .SendAsync(
                "SigningReported",
                new SigningReportDto { MessageId = messageId, State = state },
                Context.ConnectionAborted);
    }

    /// <summary>What arrives in a room is spoken and signed on the devices there, so it may only come from inside.</summary>
    private string RequireParticipant(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        string safeRoomId = roomId.Trim();
        return _coordinator.GetParticipants(safeRoomId).Any(person => person.ConnectionId == Context.ConnectionId)
            ? safeRoomId
            : throw new HubException("Entre na sala antes de falar nela.");
    }

    private async Task PublishParticipantsAsync(string roomId)
    {
        // Membership may have changed while SignalR was adding or removing the caller.
        // Read only after acquiring the gate so an older snapshot cannot arrive last.
        int index = (StringComparer.Ordinal.GetHashCode(roomId) & int.MaxValue) % ParticipantGates.Length;
        SemaphoreSlim gate = ParticipantGates[index];
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = _coordinator.GetParticipants(roomId);
            await Clients.Group(roomId).SendAsync("RoomParticipantsChanged", current, CancellationToken.None)
                .ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (roomId, _) = _coordinator.RemoveConnection(Context.ConnectionId);
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, roomId, CancellationToken.None).ConfigureAwait(false);
            await PublishParticipantsAsync(roomId).ConfigureAwait(false);
        }

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    private Task RelayWebRtcSignalAsync(string roomId, string? targetConnectionId, string signalType, string payloadJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        string safeRoomId = roomId.Trim();
        var signal = new WebRtcSignalDto
        {
            RoomId = safeRoomId,
            FromConnectionId = Context.ConnectionId,
            TargetConnectionId = string.IsNullOrWhiteSpace(targetConnectionId) ? null : targetConnectionId.Trim(),
            SignalType = signalType,
            PayloadJson = payloadJson,
        };

        IClientProxy target = string.IsNullOrWhiteSpace(signal.TargetConnectionId)
            ? Clients.OthersInGroup(safeRoomId)
            : Clients.Client(signal.TargetConnectionId);

        return target.SendAsync("ReceiveWebRtcSignal", signal, Context.ConnectionAborted);
    }
}

