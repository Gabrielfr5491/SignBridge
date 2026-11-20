using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Tests.Api;

public sealed class Via2EndpointsIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public Via2EndpointsIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostTextToSign_WithValidPortugueseAndOovName_ShouldReturnClipsAndFingerspellingUrls()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/translate/text-to-sign",
            new
            {
                text = "quero água Gabriel",
                sourceLanguage = "pt-BR",
                targetSignLocale = "LIBRAS-BR",
            });

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement root = doc.RootElement;

        root.GetProperty("crossFadeSeconds").GetDouble().Should().BeApproximately(0.22, 1e-4);
        JsonElement items = root.GetProperty("items");
        items.GetArrayLength().Should().Be(3);

        items[0].GetProperty("conceptId").GetString().Should().Be("VERB_WANT");
        items[0].GetProperty("gloss").GetString().Should().Be("QUERER");
        items[0].GetProperty("clipUrl").GetString().Should().Be("/api/clips/concepts/verb_want.glb");

        items[1].GetProperty("conceptId").GetString().Should().Be("NOUN_WATER");
        items[1].GetProperty("gloss").GetString().Should().Be("AGUA");
        items[1].GetProperty("clipUrl").GetString().Should().Be("/api/clips/concepts/noun_water.glb");

        items[2].GetProperty("isFingerspelling").GetBoolean().Should().BeTrue();
        items[2].GetProperty("fingerspellingWord").GetString().Should().Be("GABRIEL");
        JsonElement letterUrls = items[2].GetProperty("letterClipUrls");
        letterUrls.GetArrayLength().Should().Be(7);
        letterUrls[0].GetString().Should().Be("/api/clips/letters/g.glb");
        letterUrls[6].GetString().Should().Be("/api/clips/letters/l.glb");
    }

    [Fact]
    public async Task PostTextToSign_WithBlankText_ShouldReturnBadRequest()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/translate/text-to-sign",
            new { text = "   " });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetClipEndpoints_ShouldServeStrictValidGlbBinariesAndReturn404ForUnknown()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage waterResp = await client.GetAsync("/api/clips/concepts/noun_water.glb");
        waterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        waterResp.Content.Headers.ContentType?.MediaType.Should().Be("model/gltf-binary");
        byte[] waterBytes = await waterResp.Content.ReadAsByteArrayAsync();
        AvatarAnimationBuilder.ValidateGlb(waterBytes).IsValid.Should().BeTrue();

        using HttpResponseMessage letterResp = await client.GetAsync("/api/clips/letters/g.glb");
        letterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        letterResp.Content.Headers.ContentType?.MediaType.Should().Be("model/gltf-binary");
        byte[] letterBytes = await letterResp.Content.ReadAsByteArrayAsync();
        AvatarAnimationBuilder.ValidateGlb(letterBytes).IsValid.Should().BeTrue();

        using HttpResponseMessage missingResp = await client.GetAsync("/api/clips/concepts/does_not_exist.glb");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
