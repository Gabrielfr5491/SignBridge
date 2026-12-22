using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Api.Clips;

/// <summary>Address of a concept clip, including who acts on whom for Libras directional verbs.</summary>
internal static class ConceptClipUrl
{
    public static string For(string conceptId, SignLocale locale, string? directionalVector)
    {
        string url = $"/api/clips/concepts/{conceptId.ToLowerInvariant()}.glb?locale={Uri.EscapeDataString(locale.Code)}";
        bool isDirected = directionalVector is DirectionalVerbCodes.FirstToSecond or DirectionalVerbCodes.SecondToFirst
            && !string.Equals(locale.LanguageCode, SignLocale.Asl, StringComparison.Ordinal);
        return isDirected ? $"{url}&direction={directionalVector}" : url;
    }
}
