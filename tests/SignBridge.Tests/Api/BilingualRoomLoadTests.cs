using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Api.Room;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using Xunit.Abstractions;

namespace SignBridge.Tests.Api;

public sealed class BilingualRoomLoadTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const int RoomCount = 20;
    private const int ConcurrentRounds = 5;
    private static readonly string[] TestConcepts =
    [
        "VERB_HELP",
        "NOUN_WATER",
        "SYMPTOM_PAIN",
        "NOUN_DOCTOR",
        "NOUN_HOSPITAL",
    ];

    private readonly WebApplicationFactory<Program> _factory;
    private readonly ITestOutputHelper _output;

    public BilingualRoomLoadTests(WebApplicationFactory<Program> factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    [Fact]
    public async Task Hub_TwentySimultaneousRooms_100ConcurrentTranslationsAndBlendshapes_ShouldMeetP95Budget()
    {
        string prefix = $"load-{Guid.NewGuid():N}";
        var peerAs = new HubConnection[RoomCount];
        var peerBs = new HubConnection[RoomCount];
        var roundWaiters = new TaskCompletionSource<double>[RoomCount];
        var liveWaiters = new TaskCompletionSource<LiveBlendshapesRelayDto>[RoomCount];
        var receivedCounts = new int[RoomCount];
        var crossRoomErrors = new ConcurrentQueue<string>();
        var subscriptions = new List<IDisposable>(RoomCount * 2);

        try
        {
            long[] sentTicks = new long[RoomCount];
            for (int r = 0; r < RoomCount; r++)
            {
                int roomIdx = r;
                string roomId = $"{prefix}-{r:D2}";
                HubConnection a = CreateRoomConnection();
                HubConnection b = CreateRoomConnection();
                peerAs[r] = a;
                peerBs[r] = b;

                subscriptions.Add(b.On<TargetAvatarCommandDto>("ReceiveAvatarCommand", cmd =>
                {
                    long started = Volatile.Read(ref sentTicks[roomIdx]);
                    double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

                    if (!string.Equals(cmd.TargetLanguage, SignLocale.AslUs, StringComparison.Ordinal)
                        || cmd.FaceBlendshapes.Count != 52)
                    {
                        crossRoomErrors.Enqueue($"Room {roomIdx} payload validation failed.");
                        roundWaiters[roomIdx]?.TrySetException(new InvalidOperationException("Invalid command payload."));
                        return;
                    }

                    Interlocked.Increment(ref receivedCounts[roomIdx]);
                    roundWaiters[roomIdx]?.TrySetResult(elapsedMs);
                }));

                subscriptions.Add(b.On<LiveBlendshapesRelayDto>("ReceiveLiveBlendshapes", dto =>
                {
                    if (!string.Equals(dto.RoomId, roomId, StringComparison.Ordinal) || dto.FaceBlendshapes.Count != 52)
                    {
                        crossRoomErrors.Enqueue($"Room {roomIdx} live blendshape isolation failed.");
                        return;
                    }

                    liveWaiters[roomIdx]?.TrySetResult(dto);
                }));

                await Task.WhenAll(a.StartAsync(), b.StartAsync());
                await a.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, $"Sinalizante-{r}", SignLocale.LibrasBr);
                await b.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, $"Receptor-{r}", SignLocale.AslUs);
            }

            List<double> latenciesMs = new(RoomCount * ConcurrentRounds);
            float[] questionBlendshapes = new float[52];
            questionBlendshapes[43] = 0.85f; // browInnerUp (0-based canonical index)

            for (int round = 0; round < ConcurrentRounds; round++)
            {
                string concept = TestConcepts[round % TestConcepts.Length];
                for (int r = 0; r < RoomCount; r++)
                {
                    roundWaiters[r] = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                await Task.WhenAll(Enumerable.Range(0, RoomCount).Select(r =>
                {
                    string roomId = $"{prefix}-{r:D2}";
                    Volatile.Write(ref sentTicks[r], Stopwatch.GetTimestamp());
                    return peerAs[r].InvokeAsync(
                        "SendConceptSign",
                        new DirectConceptSignRequest
                        {
                            RoomId = roomId,
                            ConceptId = concept,
                            SourceLocale = SignLocale.LibrasBr,
                            DirectionalVector = DirectionalVerbCodes.FirstToSecond,
                            FaceBlendshapes = questionBlendshapes,
                        });
                }));

                double[] roundLatencies = await Task
                    .WhenAll(roundWaiters.Select(static tcs => tcs.Task))
                    .WaitAsync(TimeSpan.FromSeconds(10));

                latenciesMs.AddRange(roundLatencies);
            }

            // Also burst 20 simultaneous SendLiveBlendshapes calls (1 per room)
            for (int r = 0; r < RoomCount; r++)
            {
                liveWaiters[r] = new TaskCompletionSource<LiveBlendshapesRelayDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            await Task.WhenAll(Enumerable.Range(0, RoomCount).Select(r =>
                peerAs[r].InvokeAsync("SendLiveBlendshapes", $"{prefix}-{r:D2}", questionBlendshapes)));

            LiveBlendshapesRelayDto[] liveResults = await Task
                .WhenAll(liveWaiters.Select(static tcs => tcs.Task))
                .WaitAsync(TimeSpan.FromSeconds(10));

            liveResults.Should().HaveCount(RoomCount);
            crossRoomErrors.Should().BeEmpty();
            receivedCounts.Sum().Should().Be(RoomCount * ConcurrentRounds);

            latenciesMs.Sort();
            double p50 = Percentile(latenciesMs, 0.50);
            double p95 = Percentile(latenciesMs, 0.95);
            double p99 = Percentile(latenciesMs, 0.99);
            double max = latenciesMs[^1];

            _output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"BILINGUAL_ROOM_LOAD_METRICS rooms={RoomCount} clients={RoomCount * 2} deliveries={latenciesMs.Count} p50_ms={p50:F2} p95_ms={p95:F2} p99_ms={p99:F2} max_ms={max:F2}"));

            p95.Should().BeLessThanOrEqualTo(250.0);
        }
        finally
        {
            foreach (IDisposable s in subscriptions)
            {
                s.Dispose();
            }

            foreach (HubConnection? conn in peerAs.Concat(peerBs))
            {
                if (conn is not null)
                {
                    await conn.DisposeAsync();
                }
            }
        }
    }

    private static double Percentile(List<double> sorted, double q)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        int index = (int)Math.Ceiling(q * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private HubConnection CreateRoomConnection()
    {
        return new HubConnectionBuilder()
            .WithUrl(
                new Uri(_factory.Server.BaseAddress, "/hubs/room"),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                })
            .AddMessagePackProtocol()
            .Build();
    }
}
