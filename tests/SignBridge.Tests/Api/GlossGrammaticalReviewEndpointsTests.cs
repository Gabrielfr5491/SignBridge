using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SignBridge.Tests.Api;

public sealed class GlossGrammaticalReviewEndpointsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData(false, true, "")]
    [InlineData(true, false, "Eu não quero água.")]
    public async Task FaceNegationRequiresExplicitReviewBeforeProducingSentence(
        bool confirmed, bool requiresReview, string expected)
    {
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/translate/gloss-to-sentence",
            new
            {
                tokens = new[]
                {
                    new { conceptId = "VERB_WANT", gloss = "QUERER", directionalVector = "NONE",
                          facialExpressionHint = (string?)"NEGATION_HEAD_SHAKE", facialExpressionConfirmed = confirmed },
                    new { conceptId = "NOUN_WATER", gloss = "ÁGUA", directionalVector = "NONE",
                          facialExpressionHint = (string?)null, facialExpressionConfirmed = false },
                },
                sourceSignLocale = "LIBRAS-BR",
                targetLanguage = "pt-BR",
            });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("requiresReview").GetBoolean().Should().Be(requiresReview);
        doc.RootElement.GetProperty("sentence").GetString().Should().Be(expected);
        if (requiresReview)
        {
            doc.RootElement.GetProperty("reviewReason").GetString().Should().Be("UNCONFIRMED_NEGATION_CUE");
        }
    }
}
