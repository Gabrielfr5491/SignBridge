using System.Numerics;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Api.Training;

/// <summary>
/// Provides canonical 21-landmark MediaPipe world hand reference templates for the 40 MVP concepts,
/// supporting sagittal mirroring for left-handed signers without mutating coordinate handedness.
/// </summary>
public static class TutorReferencePoseCatalog
{
    private const int HandLandmarkCount = 21;

    private static readonly float[] FingerSegmentLengths = [0.032f, 0.044f, 0.048f, 0.042f, 0.034f];
    private static readonly float[] FingerLateralOffsetsX = [-0.048f, -0.022f, 0.0f, 0.022f, 0.044f];
    private static readonly float[] FingerKnuckleHeightY = [-0.055f, -0.095f, -0.100f, -0.094f, -0.084f];

    private static readonly Dictionary<string, ConceptNode> ConceptsById =
        MvpSemanticSeedCatalog.Concepts.ToDictionary(static c => c.ConceptId, StringComparer.Ordinal);

    public static bool TryGetConcept(string conceptId, out ConceptNode? concept)
    {
        return ConceptsById.TryGetValue(conceptId, out concept);
    }

    public static (string VariantStatus, string ProvenanceNote, bool IsUnvalidatedRegionalPilot) DescribeLocaleProvenance(
        string conceptId,
        string? locale)
    {
        string normalizedLocale = string.IsNullOrWhiteSpace(locale)
            ? SignLocale.LibrasBr
            : locale.Trim().ToUpperInvariant();

        if (string.Equals(normalizedLocale, SignLocale.LibrasBa, StringComparison.Ordinal))
        {
            return (
                "REGIONAL_PILOT_UNVALIDATED",
                "Piloto Libras (BA): variantes regionais aceitas; diferenças ainda não validadas com sinalizantes surdos da Bahia não são marcadas como erro.",
                true);
        }

        if (string.Equals(normalizedLocale, SignLocale.LibrasSp, StringComparison.Ordinal))
        {
            return (
                "REGIONAL_PILOT_UNVALIDATED",
                "Variante Libras (SP): referência em validação regional; formas regionais válidas são aceitas.",
                true);
        }

        if (string.Equals(normalizedLocale, SignLocale.AslUs, StringComparison.Ordinal))
        {
            return (
                "ASL_SEPARATE_TRACK",
                "Referência ASL (US) independente de Libras; aguardando revisão com sinalizantes surdos de ASL.",
                false);
        }

        string[] reviewedFive = ["GREETING_HELLO", "COURTESY_THANK_YOU", "VERB_WANT", "NOUN_WATER", "VERB_HELP"];
        bool isPilotReviewed = reviewedFive.Contains(conceptId.Trim().ToUpperInvariant(), StringComparer.Ordinal);
        return isPilotReviewed
            ? ("REVIEWED", "Sinal revisado do piloto inicial (LIBRAS-BR · postura de mão).", false)
            : ("REVIEWED", "Referência inicial do catálogo SignBridge (LIBRAS-BR).", false);
    }

    public static IReadOnlyList<float[]> GetAcceptedReferencePosesMediaPipe(
        string conceptId,
        bool leftHanded,
        string? locale = null)
    {
        float[] primary = GetReferenceHandMediaPipe(conceptId, leftHanded, locale);
        string normalizedLocale = string.IsNullOrWhiteSpace(locale)
            ? SignLocale.LibrasBr
            : locale.Trim().ToUpperInvariant();

        if (string.Equals(normalizedLocale, SignLocale.LibrasBa, StringComparison.Ordinal)
            || string.Equals(normalizedLocale, SignLocale.LibrasSp, StringComparison.Ordinal))
        {
            float[] baseForm = GetReferenceHandMediaPipe(conceptId, leftHanded, SignLocale.LibrasBr);
            return [primary, baseForm];
        }

        return [primary];
    }

    /// <summary>
    /// Generates a deterministic 21-point (<c>63</c>-float) reference hand pose in MediaPipe world space.
    /// </summary>
    public static float[] GetReferenceHandMediaPipe(string conceptId, bool leftHanded, string? locale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        string normalizedConceptId = conceptId.Trim().ToUpperInvariant();

        if (!ConceptsById.TryGetValue(normalizedConceptId, out ConceptNode? concept))
        {
            throw new ArgumentException($"Unknown MVP concept '{conceptId}'.", nameof(conceptId));
        }

        float[] curlPerFingerDeg = ResolveCurlProfileDegrees(normalizedConceptId, concept.Category, locale);
        float handednessSign = leftHanded ? -1f : 1f;

        Vector3 wrist = new(0.18f * handednessSign, 0.08f, -0.25f);
        float[] flat = new float[HandLandmarkCount * 3];
        flat[0] = wrist.X;
        flat[1] = wrist.Y;
        flat[2] = wrist.Z;

        for (int finger = 0; finger < 5; finger++)
        {
            float baseX = wrist.X + (FingerLateralOffsetsX[finger] * handednessSign);
            float baseY = wrist.Y + FingerKnuckleHeightY[finger];
            float baseZ = wrist.Z;

            Vector3 current = new(baseX, baseY, baseZ);
            int mcpIdx = (1 + (finger * 4)) * 3;
            flat[mcpIdx] = current.X;
            flat[mcpIdx + 1] = current.Y;
            flat[mcpIdx + 2] = current.Z;

            float stepAngleDeg = curlPerFingerDeg[finger];
            float cumulativeDeg = stepAngleDeg * 0.25f;
            float segLen = FingerSegmentLengths[finger];

            for (int phalanx = 1; phalanx <= 3; phalanx++)
            {
                cumulativeDeg += stepAngleDeg;
                float rad = cumulativeDeg * (MathF.PI / 180f);
                // Extends upward (-Y in MediaPipe) and curls forward toward viewer (-Z in MediaPipe)
                float dy = -segLen * MathF.Cos(rad);
                float dz = -segLen * MathF.Sin(rad);
                current = new Vector3(current.X, current.Y + dy, current.Z + dz);

                int idx = (1 + (finger * 4) + phalanx) * 3;
                flat[idx] = current.X;
                flat[idx + 1] = current.Y;
                flat[idx + 2] = current.Z;
            }
        }

        return flat;
    }

    /// <summary>
    /// Converts a flat MediaPipe world-space coordinate list (<c>3 * N</c> floats) into glTF 2.0 <see cref="Vector3"/> points.
    /// </summary>
    public static Vector3[] ConvertMediaPipeFloatsToGltfVectors(IReadOnlyList<float> flatCoords)
    {
        ArgumentNullException.ThrowIfNull(flatCoords);
        if (flatCoords.Count % 3 != 0)
        {
            throw new ArgumentException("Coordinate array length must be a multiple of 3.", nameof(flatCoords));
        }

        int pointCount = flatCoords.Count / 3;
        Vector3[] vectors = new Vector3[pointCount];

        for (int i = 0; i < pointCount; i++)
        {
            int offset = i * 3;
            float x = flatCoords[offset];
            float y = flatCoords[offset + 1];
            float z = flatCoords[offset + 2];

            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
            {
                throw new ArgumentException("All landmark coordinates must be finite numbers.", nameof(flatCoords));
            }

            vectors[i] = CoordinateAxisConverter.MediaPipeToGltf(new Vector3(x, y, z));
        }

        return vectors;
    }

    private static float[] ResolveCurlProfileDegrees(string conceptId, string category, string? locale)
    {
        if (string.Equals(locale, SignLocale.LibrasBa, StringComparison.OrdinalIgnoreCase)
            && conceptId is "NOUN_HOME" or "NOUN_FAMILY" or "NOUN_WORK")
        {
            return [18f, 12f, 14f, 16f, 18f];
        }

        if (conceptId is "PRONOUN_I" or "PRONOUN_YOU" or "VERB_ASK" or "VERB_TELL")
        {
            return [24f, 4f, 65f, 70f, 70f];
        }

        if (conceptId is "SYMPTOM_PAIN" or "URGENCY_EMERGENCY" or "VERB_WANT")
        {
            return [28f, 42f, 46f, 48f, 48f];
        }

        if (string.Equals(category, "NUMBER", StringComparison.OrdinalIgnoreCase))
        {
            return [8f, 4f, 4f, 4f, 4f];
        }

        // Open/neutral default sign handshape (e.g. VERB_HELP, GREETING_HELLO, COURTESY_THANK_YOU)
        return [14f, 4f, 6f, 8f, 10f];
    }
}
