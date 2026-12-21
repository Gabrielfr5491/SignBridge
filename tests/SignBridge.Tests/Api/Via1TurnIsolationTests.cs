using System.Numerics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;

namespace SignBridge.Tests.Api;

public sealed class Via1TurnIsolationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public Via1TurnIsolationTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public void NewTurnOnSameConnection_ResetsSentenceAndDismissesRetiredSession()
    {
        var registry = _factory.Services.GetRequiredService<Via1ClassifierRegistry>();
        var coordinator = new Via1SessionCoordinator(registry);
        long timestamp = 0;
        Via1SegmentDispatch? RunTurn(string session)
        {
            Via1SegmentDispatch? last = null;
            void Feed(Vector3 wrist)
            {
                timestamp += 33;
                if (coordinator.TryProcessFrame("same-connection",
                    BuildSyntheticFrame(session, timestamp, wrist), "pt-BR", out var result))
                {
                    last = result;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                Feed(new Vector3(0.2f, 0.3f, 0));
            }
            for (int i = 0; i < 16; i++)
            {
                Feed(new Vector3(0.2f, 0, -0.05f * i));
            }
            for (int i = 0; i < 8; i++)
            {
                Feed(new Vector3(0.2f, 0, -0.75f));
            }
            return last;
        }
        var before = RunTurn("turn-one");
        before.Should().NotBeNull();
        before!.Provisional.TokenCount.Should().Be(1);
        var after = RunTurn("turn-two");
        after.Should().NotBeNull();
        after!.Provisional.TokenCount.Should().Be(1);
        after.RefinementRequest.Tokens.Should().HaveCount(1);
        after.SequenceId.Should().BeGreaterThan(before.SequenceId);
        coordinator.TryProcessFrame("same-connection",
            BuildSyntheticFrame("turn-one", timestamp + 33, new Vector3(0.2f, 0.3f, 0)),
            "pt-BR", out var stale, out var status).Should().BeFalse();
        stale.Should().BeNull();
        status.Should().BeNull();
    }

    [Fact]
    public void SameCameraSession_ReportsNewDetectionForEachGesture()
    {
        var registry = _factory.Services.GetRequiredService<Via1ClassifierRegistry>();
        var coordinator = new Via1SessionCoordinator(registry);
        List<Via1CameraRecognitionStatus> statuses = [];
        long timestamp = 0;
        void Feed(float z)
        {
            timestamp += 33;
            coordinator.TryProcessFrame("continuous-connection",
                BuildSyntheticFrame("continuous", timestamp, new Vector3(0.2f, 0.1f, z)),
                "pt-BR", out _, out var status);
            if (status is not null)
            {
                statuses.Add(status);
            }
        }
        for (int i = 0; i < 10; i++)
        {
            Feed(0f);
        }
        for (int i = 1; i <= 16; i++)
        {
            Feed(-0.05f * i);
        }
        for (int i = 0; i < 12; i++)
        {
            Feed(-0.8f);
        }
        for (int i = 1; i <= 16; i++)
        {
            Feed(-0.8f + 0.05f * i);
        }
        for (int i = 0; i < 12; i++)
        {
            Feed(0f);
        }
        statuses.Count(status => status.State == "DETECTING_SIGN").Should().Be(2);
        statuses.Should().OnlyContain(status => status.SessionId == "continuous");
    }

    private static HolisticFramePayload BuildSyntheticFrame(
        string sessionId,
        long timestampMs,
        Vector3 rightWristMp)
    {
        float[] pose = new float[33 * 3];
        pose[(11 * 3) + 0] = -0.2f;
        pose[(12 * 3) + 0] = 0.2f;
        pose[(13 * 3) + 0] = -0.3f;
        pose[(13 * 3) + 1] = 0.25f;
        pose[(14 * 3) + 0] = 0.3f;
        pose[(14 * 3) + 1] = 0.25f;
        pose[(15 * 3) + 0] = -0.2f;
        pose[(15 * 3) + 1] = 0.3f;
        pose[(16 * 3) + 0] = rightWristMp.X;
        pose[(16 * 3) + 1] = rightWristMp.Y;
        pose[(16 * 3) + 2] = rightWristMp.Z;

        float[] rightHand = new float[21 * 3];
        for (int i = 0; i < 21; i++)
        {
            rightHand[(i * 3) + 0] = rightWristMp.X;
            rightHand[(i * 3) + 1] = rightWristMp.Y - (i * 0.005f);
            rightHand[(i * 3) + 2] = rightWristMp.Z;
        }

        return new HolisticFramePayload
        {
            SessionId = sessionId,
            TimestampMs = timestampMs,
            SourceLanguage = "LIBRAS-BR",
            IsMirrored = false,
            PoseWorldLandmarks = pose,
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = rightHand,
            FaceBlendshapes = new float[52],
        };
    }
}

