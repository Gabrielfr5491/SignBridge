using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Core.Contracts;

namespace SignBridge.Tests.Hubs;

public sealed class SignHubMessagePackIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SignHubMessagePackIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task HealthEndpoint_ShouldReturnOk()
    {
        using HttpClient client = _factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync("/health");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task EchoFrame_OverMessagePackHub_ShouldEchoLeftHandLandmarksAndIncrementSequence()
    {
        await using HubConnection connection = new HubConnectionBuilder()
            .WithUrl(
                new Uri(_factory.Server.BaseAddress, "/hubs/sign"),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                })
            .AddMessagePackProtocol()
            .Build();

        await connection.StartAsync();

        float[] leftHand = Enumerable.Range(0, 63).Select(static i => i * 0.01f).ToArray();
        float[] blendshapes = Enumerable.Range(0, 52).Select(static i => i / 52.0f).ToArray();

        var firstPayload = new HolisticFramePayload
        {
            SessionId = "e2e-session",
            TimestampMs = 1001L,
            SourceLanguage = "LIBRAS-BR",
            IsMirrored = false,
            PoseWorldLandmarks = Enumerable.Range(0, 99).Select(static i => i * 0.002f).ToArray(),
            LeftHandWorldLandmarks = leftHand,
            RightHandWorldLandmarks = [],
            FaceBlendshapes = blendshapes,
        };

        HolisticEchoDto firstEcho = await connection.InvokeAsync<HolisticEchoDto>("EchoFrame", firstPayload);

        firstEcho.SessionId.Should().Be("e2e-session");
        firstEcho.ClientTimestampMs.Should().Be(1001L);
        firstEcho.ServerTimestampMs.Should().BeGreaterThan(0L);
        firstEcho.FrameSequence.Should().Be(1L);
        firstEcho.HasLeftHand.Should().BeTrue();
        firstEcho.LeftHandWorldLandmarks.Should().Equal(leftHand);
        firstEcho.FaceBlendshapes.Should().Equal(blendshapes);

        var secondPayload = firstPayload with
        {
            TimestampMs = 1034L,
            LeftHandWorldLandmarks = [],
        };

        HolisticEchoDto secondEcho = await connection.InvokeAsync<HolisticEchoDto>("EchoFrame", secondPayload);

        secondEcho.FrameSequence.Should().Be(2L);
        secondEcho.HasLeftHand.Should().BeFalse();
        secondEcho.LeftHandWorldLandmarks.Should().BeEmpty();
    }
}

