using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SignBridge.Tests.Api;

public sealed class LgpdPrivacyAuditTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string[] ForbiddenMediaKeys =
    [
        "videoBase64",
        "rawVideo",
        "audioBase64",
        "imageBase64",
        "frameDataUrl",
    ];

    private static readonly float[] LeftChestHandGltf = [-0.22f, -0.35f, 0.10f];
    private static readonly float[] AwayHandGltf = [0.65f, 0.10f, 0.50f];
    private static readonly float[] ZeroBlendshapes = new float[52];

    private readonly WebApplicationFactory<Program> _factory;

    public LgpdPrivacyAuditTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TriageAndTrainingEndpoints_WithoutConsent_MustFailClosed()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage triageNoConsent = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = false,
                consentVersion = "lgpd-v1",
                handPositionGltf = LeftChestHandGltf,
                faceBlendshapes = ZeroBlendshapes,
            });
        triageNoConsent.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await triageNoConsent.Content.ReadAsStringAsync()).Should().Contain("LGPD");

        using HttpResponseMessage trainingNoConsent = await client.PostAsJsonAsync(
            "/api/training/samples",
            new
            {
                participantId = "audit-no-consent",
                conceptId = "VERB_HELP",
                locale = "LIBRAS-BR",
                consentAccepted = false,
                consentVersion = "lgpd-v1",
                frames = BuildSyntheticPoseFrames(6),
            });
        trainingNoConsent.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await trainingNoConsent.Content.ReadAsStringAsync()).Should().Contain("LGPD");
    }

    [Fact]
    public async Task TriageAndTrainingEndpoints_WithForbiddenRawMediaFields_MustRejectAllVariants()
    {
        using HttpClient client = _factory.CreateClient();
        object[] frames = BuildSyntheticPoseFrames(6);

        foreach (string key in ForbiddenMediaKeys)
        {
            Dictionary<string, object> trainingPayload = new(StringComparer.Ordinal)
            {
                ["participantId"] = "audit-raw-media",
                ["conceptId"] = "VERB_HELP",
                ["locale"] = "LIBRAS-BR",
                ["consentAccepted"] = true,
                ["consentVersion"] = "lgpd-v1",
                ["frames"] = frames,
                [key] = "ZmFrZS1tZWRpYS1wYXlsb2Fk",
            };

            using HttpResponseMessage trainingResp = await client.PostAsJsonAsync("/api/training/samples", trainingPayload);
            trainingResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await trainingResp.Content.ReadAsStringAsync()).Should().Contain("LGPD");

            Dictionary<string, object> triagePayload = new(StringComparer.Ordinal)
            {
                ["consentAccepted"] = true,
                ["consentVersion"] = "lgpd-v1",
                ["handPositionGltf"] = LeftChestHandGltf,
                ["faceBlendshapes"] = ZeroBlendshapes,
                [key] = "ZmFrZS1tZWRpYS1wYXlsb2Fk",
            };

            using HttpResponseMessage triageResp = await client.PostAsJsonAsync("/api/triage/evaluate", triagePayload);
            triageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await triageResp.Content.ReadAsStringAsync()).Should().Contain("LGPD");
        }
    }

    [Fact]
    public async Task TrainingRetention_PersistsOnlyLandmarksAndErasesAllArtifactsOnDelete()
    {
        using HttpClient client = _factory.CreateClient();
        string participantId = $"lgpd-audit-{Guid.NewGuid():N}";
        object[] frames = BuildSyntheticPoseFrames(15);

        try
        {
            using HttpResponseMessage createResp = await client.PostAsJsonAsync(
                "/api/training/samples",
                new
                {
                    participantId,
                    conceptId = "VERB_HELP",
                    locale = "LIBRAS-BR",
                    consentAccepted = true,
                    consentVersion = "lgpd-v1",
                    frames,
                });

            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            using JsonDocument createDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
            string clipUrl = createDoc.RootElement.GetProperty("clipUrl").GetString()!;
            string datasetPath = createDoc.RootElement.GetProperty("datasetFilePath").GetString()!;

            File.Exists(datasetPath).Should().BeTrue();
            string rawJson = await File.ReadAllTextAsync(datasetPath);
            rawJson.Should().NotContainAny("video", "audio", "image", "frameDataUrl");

            using HttpResponseMessage deleteResp = await client.DeleteAsync($"/api/training/participants/{participantId}");
            deleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument delDoc = JsonDocument.Parse(await deleteResp.Content.ReadAsStringAsync());
            delDoc.RootElement.GetProperty("deletedSamples").GetInt32().Should().BeGreaterThanOrEqualTo(1);

            File.Exists(datasetPath).Should().BeFalse();

            using HttpResponseMessage clipAfterDelete = await client.GetAsync(clipUrl);
            clipAfterDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await client.DeleteAsync($"/api/training/participants/{participantId}");
        }
    }

    [Fact]
    public async Task TriageEvaluate_AlwaysEnforcesNonDiagnosticDisclaimerAndHumanConfirmation()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage neutralResp = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = true,
                consentVersion = "lgpd-v1",
                handPositionGltf = AwayHandGltf,
                faceBlendshapes = ZeroBlendshapes,
            });

        neutralResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await neutralResp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("requiresHumanConfirmation").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("disclaimer").GetString().Should().Contain("não realiza diagnóstico");
    }

    private static object[] BuildSyntheticPoseFrames(int count)
    {
        object[] frames = new object[count];
        for (int i = 0; i < count; i++)
        {
            float lift = MathF.Sin(MathF.PI * i / Math.Max(1, count - 1));
            float[] pose = new float[33 * 3];
            pose[(11 * 3) + 0] = -0.20f;
            pose[(12 * 3) + 0] = 0.20f;
            pose[(13 * 3) + 0] = -0.26f;
            pose[(13 * 3) + 1] = 0.28f;
            pose[(14 * 3) + 0] = 0.26f;
            pose[(14 * 3) + 1] = 0.28f - (0.08f * lift);
            pose[(15 * 3) + 0] = -0.20f;
            pose[(15 * 3) + 1] = 0.40f;
            pose[(16 * 3) + 0] = 0.20f;
            pose[(16 * 3) + 1] = 0.15f - (0.25f * lift);
            pose[(16 * 3) + 2] = -0.22f - (0.15f * lift);

            float[] rightHand = new float[21 * 3];
            rightHand[0] = pose[(16 * 3) + 0];
            rightHand[1] = pose[(16 * 3) + 1];
            rightHand[2] = pose[(16 * 3) + 2];
            for (int f = 0; f < 5; f++)
            {
                float xOff = (f - 2) * 0.018f;
                for (int j = 0; j < 4; j++)
                {
                    int idx = (1 + (f * 4) + j) * 3;
                    rightHand[idx + 0] = rightHand[0] + xOff;
                    rightHand[idx + 1] = rightHand[1] - (0.045f * (j + 1));
                    rightHand[idx + 2] = rightHand[2] - (0.01f * lift * j);
                }
            }

            frames[i] = new
            {
                timestampMs = 1_000L + (i * 33L),
                poseWorldLandmarks = pose,
                leftHandWorldLandmarks = Array.Empty<float>(),
                rightHandWorldLandmarks = rightHand,
                faceBlendshapes = ZeroBlendshapes,
            };
        }

        return frames;
    }
}

