using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Tests.Api;

public sealed class TrainingStudioAndTutorTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TrainingStudioAndTutorTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetCatalog_ShouldReturn40ConceptsAndSupportedLocales()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/training/catalog");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement concepts = doc.RootElement.GetProperty("concepts");
        JsonElement locales = doc.RootElement.GetProperty("locales");

        concepts.GetArrayLength().Should().Be(40);
        locales.EnumerateArray().Select(static e => e.GetString()).Should().Contain(
            ["LIBRAS-BR", "LIBRAS-BA", "LIBRAS-SP", "ASL-US"]);
    }

    [Fact]
    public async Task PostTrainingSample_WithoutConsentOrWithForbiddenRawVideo_ShouldReturnBadRequest()
    {
        using HttpClient client = _factory.CreateClient();
        object[] frames = BuildSyntheticPoseFrames(10);

        using HttpResponseMessage noConsentResp = await client.PostAsJsonAsync(
            "/api/training/samples",
            new
            {
                participantId = "test-no-consent",
                conceptId = "VERB_HELP",
                locale = "LIBRAS-BR",
                consentAccepted = false,
                consentVersion = "lgpd-v1",
                frames,
            });

        noConsentResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpResponseMessage videoResp = await client.PostAsJsonAsync(
            "/api/training/samples",
            new
            {
                participantId = "test-raw-video",
                conceptId = "VERB_HELP",
                locale = "LIBRAS-BR",
                consentAccepted = true,
                consentVersion = "lgpd-v1",
                videoBase64 = "AAAA",
                frames,
            });

        videoResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        string videoErr = await videoResp.Content.ReadAsStringAsync();
        videoErr.Should().Contain("LGPD");
    }

    [Fact]
    public async Task PostTrainingSample_ThenGetClip_ThenDeleteParticipant_ShouldProduceValidatedGlbAndEraseData()
    {
        using HttpClient client = _factory.CreateClient();
        string participantId = $"lgpd-test-{Guid.NewGuid():N}";
        object[] frames = BuildSyntheticPoseFrames(90);

        try
        {
            using HttpResponseMessage createResp = await client.PostAsJsonAsync(
                "/api/training/samples",
                new
                {
                    participantId,
                    conceptId = "VERB_HELP",
                    locale = "LIBRAS-BA",
                    consentAccepted = true,
                    consentVersion = "lgpd-v1",
                    frames,
                });

            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            using JsonDocument createDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
            JsonElement root = createDoc.RootElement;

            string sampleId = root.GetProperty("sampleId").GetString()!;
            string clipUrl = root.GetProperty("clipUrl").GetString()!;
            string datasetPath = root.GetProperty("datasetFilePath").GetString()!;

            root.GetProperty("glbValid").GetBoolean().Should().BeTrue();
            root.GetProperty("landmarksOnly").GetBoolean().Should().BeTrue();
            root.GetProperty("frameCount").GetInt32().Should().Be(90);
            root.GetProperty("locale").GetString().Should().Be("LIBRAS-BA");
            File.Exists(datasetPath).Should().BeTrue();

            string persistedJson = await File.ReadAllTextAsync(datasetPath);
            using JsonDocument savedDoc = JsonDocument.Parse(persistedJson);
            savedDoc.RootElement.GetProperty("conceptId").GetString().Should().Be("VERB_HELP");
            savedDoc.RootElement.GetProperty("signerId").GetString().Should().Be(participantId);
            savedDoc.RootElement.GetProperty("frames").GetArrayLength().Should().Be(90);
            persistedJson.Should().NotContain("videoBase64");

            using HttpResponseMessage clipResp = await client.GetAsync(clipUrl);
            clipResp.StatusCode.Should().Be(HttpStatusCode.OK);
            clipResp.Content.Headers.ContentType?.MediaType.Should().Be("model/gltf-binary");
            byte[] glbBytes = await clipResp.Content.ReadAsByteArrayAsync();
            AvatarAnimationBuilder.ValidateGlb(glbBytes).IsValid.Should().BeTrue();

            using HttpResponseMessage listResp = await client.GetAsync($"/api/training/samples?participantId={participantId}");
            listResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync());
            listDoc.RootElement.GetArrayLength().Should().Be(1);

            using HttpResponseMessage deleteResp = await client.DeleteAsync($"/api/training/participants/{participantId}");
            deleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument delDoc = JsonDocument.Parse(await deleteResp.Content.ReadAsStringAsync());
            delDoc.RootElement.GetProperty("deletedSamples").GetInt32().Should().Be(1);
            delDoc.RootElement.GetProperty("deletedClips").GetInt32().Should().Be(1);

            File.Exists(datasetPath).Should().BeFalse();

            using HttpResponseMessage deletedClipResp = await client.GetAsync(clipUrl);
            deletedClipResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

            using HttpResponseMessage listAfterDeleteResp = await client.GetAsync($"/api/training/samples?participantId={participantId}");
            listAfterDeleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument afterDoc = JsonDocument.Parse(await listAfterDeleteResp.Content.ReadAsStringAsync());
            afterDoc.RootElement.GetArrayLength().Should().Be(0);
        }
        finally
        {
            await client.DeleteAsync($"/api/training/participants/{participantId}");
        }
    }

    [Fact]
    public async Task TutorEvaluate_MatchingAmberRedAndLeftHandedMirrored_ShouldClassifyExpectedBands()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage refResp = await client.GetAsync("/api/tutor/reference/VERB_HELP?leftHanded=false");
        refResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument refDoc = JsonDocument.Parse(await refResp.Content.ReadAsStringAsync());
        float[] referenceRightHand = refDoc.RootElement
            .GetProperty("handWorldLandmarks")
            .EnumerateArray()
            .Select(static e => e.GetSingle())
            .ToArray();
        referenceRightHand.Should().HaveCount(63);

        using HttpResponseMessage greenResp = await client.PostAsJsonAsync(
            "/api/tutor/evaluate",
            new
            {
                conceptId = "VERB_HELP",
                studentHandWorldLandmarks = referenceRightHand,
                isLeftHand = false,
                mirrorTargetForLeftHanded = false,
            });
        greenResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument greenDoc = JsonDocument.Parse(await greenResp.Content.ReadAsStringAsync());
        greenDoc.RootElement.GetProperty("overallBand").GetString().Should().Be("Green");
        greenDoc.RootElement.GetProperty("overallColorHex").GetString().Should().Be("#10B981");
        greenDoc.RootElement.GetProperty("maxErrorDegrees").GetSingle().Should().BeLessThan(1.0f);
        greenDoc.RootElement.GetProperty("redHints").GetArrayLength().Should().Be(0);

        float[] amberHand = RotateIndexFingerAroundMcp(referenceRightHand, 25f);
        using HttpResponseMessage amberResp = await client.PostAsJsonAsync(
            "/api/tutor/evaluate",
            new
            {
                conceptId = "VERB_HELP",
                studentHandWorldLandmarks = amberHand,
                isLeftHand = false,
                mirrorTargetForLeftHanded = false,
            });
        amberResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument amberDoc = JsonDocument.Parse(await amberResp.Content.ReadAsStringAsync());
        amberDoc.RootElement.GetProperty("overallBand").GetString().Should().Be("Amber");
        amberDoc.RootElement.GetProperty("overallColorHex").GetString().Should().Be("#F59E0B");

        float[] redHand = RotateIndexFingerAroundMcp(referenceRightHand, 65f);
        using HttpResponseMessage redResp = await client.PostAsJsonAsync(
            "/api/tutor/evaluate",
            new
            {
                conceptId = "VERB_HELP",
                studentHandWorldLandmarks = redHand,
                isLeftHand = false,
                mirrorTargetForLeftHanded = false,
            });
        redResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument redDoc = JsonDocument.Parse(await redResp.Content.ReadAsStringAsync());
        redDoc.RootElement.GetProperty("overallBand").GetString().Should().Be("Red");
        redDoc.RootElement.GetProperty("overallColorHex").GetString().Should().Be("#EF4444");
        redDoc.RootElement.GetProperty("maxErrorDegrees").GetSingle().Should().BeGreaterThan(25.0f);
        string[] hints = redDoc.RootElement.GetProperty("redHints").EnumerateArray().Select(static e => e.GetString()!).ToArray();
        hints.Should().Contain(static h => h.Contains("Index", StringComparison.Ordinal));

        using HttpResponseMessage leftRefResp = await client.GetAsync("/api/tutor/reference/VERB_HELP?leftHanded=true");
        leftRefResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument leftRefDoc = JsonDocument.Parse(await leftRefResp.Content.ReadAsStringAsync());
        float[] mirroredLeftHand = leftRefDoc.RootElement
            .GetProperty("handWorldLandmarks")
            .EnumerateArray()
            .Select(static e => e.GetSingle())
            .ToArray();

        using HttpResponseMessage leftMatchResp = await client.PostAsJsonAsync(
            "/api/tutor/evaluate",
            new
            {
                conceptId = "VERB_HELP",
                studentHandWorldLandmarks = mirroredLeftHand,
                isLeftHand = true,
                mirrorTargetForLeftHanded = true,
            });
        leftMatchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument leftMatchDoc = JsonDocument.Parse(await leftMatchResp.Content.ReadAsStringAsync());
        leftMatchDoc.RootElement.GetProperty("overallBand").GetString().Should().Be("Green");
        leftMatchDoc.RootElement.GetProperty("maxErrorDegrees").GetSingle().Should().BeLessThan(1.0f);
        leftMatchDoc.RootElement.GetProperty("joints")[0].GetProperty("jointName").GetString().Should().StartWith("LeftHand");
    }

    private static object[] BuildSyntheticPoseFrames(int count)
    {
        object[] frames = new object[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / MathF.Max(1f, count - 1);
            float lift = MathF.Sin(MathF.PI * t);

            float[] pose = new float[33 * 3];
            // Shoulders (11, 12)
            pose[(11 * 3) + 0] = -0.2f;
            pose[(12 * 3) + 0] = 0.2f;
            // Elbows (13, 14) in MediaPipe (+Y is down)
            pose[(13 * 3) + 0] = -0.26f;
            pose[(13 * 3) + 1] = 0.28f;
            pose[(14 * 3) + 0] = 0.26f;
            pose[(14 * 3) + 1] = 0.28f - (0.08f * lift);
            // Wrists (15, 16)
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
                faceBlendshapes = new float[52],
            };
        }

        return frames;
    }

    private static float[] RotateIndexFingerAroundMcp(float[] landmarks63, float angleDegrees)
    {
        float[] copy = [.. landmarks63];
        const int mcpIdx = 5 * 3;
        float ox = copy[mcpIdx];
        float oy = copy[mcpIdx + 1];
        float oz = copy[mcpIdx + 2];

        float rad = angleDegrees * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);

        for (int joint = 6; joint <= 8; joint++)
        {
            int idx = joint * 3;
            float dx = copy[idx] - ox;
            float dy = copy[idx + 1] - oy;
            float dz = copy[idx + 2] - oz;

            copy[idx] = ox + dx;
            copy[idx + 1] = oy + (dy * cos) - (dz * sin);
            copy[idx + 2] = oz + (dy * sin) + (dz * cos);
        }

        return copy;
    }

    [Fact]
    public async Task TutorEndpoints_ShouldExposeHumanGuidanceAndRegionalVariantTolerance()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage baRefResp = await client.GetAsync("/api/tutor/reference/GREETING_HELLO?locale=LIBRAS-BA");
        baRefResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument baRefDoc = JsonDocument.Parse(await baRefResp.Content.ReadAsStringAsync());
        baRefDoc.RootElement.GetProperty("variantStatus").GetString().Should().NotBeNullOrWhiteSpace();
        baRefDoc.RootElement.GetProperty("provenanceNote").GetString().Should().Contain("Bahia");

        float[] landmarks = baRefDoc.RootElement.GetProperty("handWorldLandmarks")
            .EnumerateArray().Select(static x => x.GetSingle()).ToArray();
        float[] slightlyVaried = RotateIndexFingerAroundMcp(landmarks, 20f);

        using HttpResponseMessage baEvalResp = await client.PostAsJsonAsync(
            "/api/tutor/evaluate",
            new
            {
                conceptId = "GREETING_HELLO",
                locale = "LIBRAS-BA",
                isLeftHand = false,
                studentHandWorldLandmarks = slightlyVaried,
            });
        baEvalResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument baEvalDoc = JsonDocument.Parse(await baEvalResp.Content.ReadAsStringAsync());
        baEvalDoc.RootElement.GetProperty("overallBand").GetString().Should().NotBe("Red");
        baEvalDoc.RootElement.GetProperty("humanSummary").GetString().Should().NotBeNullOrWhiteSpace();
    }
}

