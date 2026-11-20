using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using SignBridge.Core.Contracts;

namespace SignBridge.Api.Hubs;

/// <summary>
/// Real-time binary SignalR hub handling holistic frame echo for the Etapa 2 walking skeleton.
/// </summary>
public sealed class SignHub : Hub
{
    private static readonly ConcurrentDictionary<string, long> ConnectionSequences = new();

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

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        ConnectionSequences.TryRemove(Context.ConnectionId, out _);
        return base.OnDisconnectedAsync(exception);
    }
}

