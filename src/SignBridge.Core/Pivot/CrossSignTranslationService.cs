using System.Globalization;
using System.Text;
using SignBridge.Core.Contracts;

namespace SignBridge.Core.Pivot;

/// <summary>
/// Translates LIBRAS ↔ ASL through the universal semantic pivot (<c>ConceptId</c>),
/// preserving directional verb vectors and live 52 ARKit facial blendshapes verbatim,
/// with manual alphabet fingerspelling for proper nouns and out-of-vocabulary terms.
/// </summary>
public sealed class CrossSignTranslationService
{
    /// <summary>
    /// Reserved concept identifier emitted when routing proper nouns or unknown words to fingerspelling.
    /// </summary>
    public const string FingerspellingConceptId = "FINGERSPELLING";

    private readonly ISemanticPivotRepository _repository;

    public CrossSignTranslationService(ISemanticPivotRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    /// <summary>
    /// Translates a source concept, gloss or proper noun into target sign-language packets and avatar commands.
    /// </summary>
    public async Task<CrossSignTranslationResult> TranslateAsync(
        CrossSignTranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RoomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SenderId);

        SignLocale sourceLocale = SignLocale.Parse(request.SourceLocale);
        SignLocale targetLocale = SignLocale.Parse(request.TargetLocale);
        float[] blendshapesSnapshot = [.. request.FaceBlendshapes];

        if (request.IsProperNoun)
        {
            string rawProperNoun = request.ProperNounText ?? request.SourceGloss
                ?? throw new ArgumentException("Proper noun text or source gloss is required when IsProperNoun is true.", nameof(request));

            return await BuildFingerspellingResultAsync(
                request,
                sourceLocale,
                targetLocale,
                rawProperNoun,
                blendshapesSnapshot,
                cancellationToken).ConfigureAwait(false);
        }

        string? resolvedConceptId = null;
        string sourceValidationStatus = LinguisticValidationStatus.PendingValidation;

        if (!string.IsNullOrWhiteSpace(request.ConceptId))
        {
            ConceptNode? concept = await _repository.GetConceptAsync(request.ConceptId.Trim(), cancellationToken).ConfigureAwait(false);
            if (concept is not null)
            {
                resolvedConceptId = concept.ConceptId;
                (SignVariant? srcVariant, _) = await _repository.ResolveVariantAsync(
                    concept.ConceptId,
                    sourceLocale,
                    cancellationToken).ConfigureAwait(false);

                if (srcVariant is not null)
                {
                    sourceValidationStatus = srcVariant.ValidationStatus;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(request.SourceGloss))
        {
            (SignVariant? matchedSource, _) = await _repository.FindVariantByGlossAsync(
                sourceLocale,
                request.SourceGloss,
                cancellationToken).ConfigureAwait(false);

            if (matchedSource is not null)
            {
                resolvedConceptId = matchedSource.ConceptId;
                sourceValidationStatus = matchedSource.ValidationStatus;
            }
        }
        else
        {
            throw new ArgumentException(
                "Either ConceptId, SourceGloss or ProperNounText must be provided.",
                nameof(request));
        }

        if (resolvedConceptId is not null)
        {
            (SignVariant? targetVariant, bool usedRegionalFallback) = await _repository.ResolveVariantAsync(
                resolvedConceptId,
                targetLocale,
                cancellationToken).ConfigureAwait(false);

            if (targetVariant is not null)
            {
                return BuildLexicalPivotResult(
                    request,
                    sourceLocale,
                    targetLocale,
                    resolvedConceptId,
                    targetVariant,
                    sourceValidationStatus,
                    usedRegionalFallback,
                    blendshapesSnapshot);
            }
        }

        string fallbackText = !string.IsNullOrWhiteSpace(request.SourceGloss)
            ? request.SourceGloss!
            : request.ConceptId!;

        return await BuildFingerspellingResultAsync(
            request,
            sourceLocale,
            targetLocale,
            fallbackText,
            blendshapesSnapshot,
            cancellationToken).ConfigureAwait(false);
    }

    private static CrossSignTranslationResult BuildLexicalPivotResult(
        CrossSignTranslationRequest request,
        SignLocale sourceLocale,
        SignLocale targetLocale,
        string conceptId,
        SignVariant targetVariant,
        string sourceValidationStatus,
        bool usedRegionalFallback,
        float[] blendshapesSnapshot)
    {
        var packet = new SignToSignPacketDto
        {
            RoomId = request.RoomId,
            SenderId = request.SenderId,
            TimestampMs = request.TimestampMs,
            SourceLanguage = sourceLocale.Code,
            TargetLanguage = targetLocale.Code,
            ConceptId = conceptId,
            Gloss = targetVariant.Gloss,
            DirectionalVector = request.DirectionalVector,
            FingerspellingWord = null,
            FaceBlendshapes = blendshapesSnapshot,
        };

        var avatarCommand = new TargetAvatarCommandDto
        {
            CommandId = BuildCommandId(request.RoomId, request.TimestampMs, conceptId),
            TimestampMs = request.TimestampMs,
            TargetLanguage = targetLocale.Code,
            ConceptId = conceptId,
            AnimationClipUrl = targetVariant.AnimationClipUrl,
            FingerspellingFallback = null,
            DirectionalVector = request.DirectionalVector,
            CrossFadeSeconds = 0.22f,
            FaceBlendshapes = blendshapesSnapshot,
            SubtitleText = targetVariant.Gloss,
        };

        return new CrossSignTranslationResult(
            ConceptId: conceptId,
            Packet: packet,
            AvatarCommand: avatarCommand,
            IsFingerspelled: false,
            FingerspellingSteps: [],
            SourceValidationStatus: sourceValidationStatus,
            TargetValidationStatus: targetVariant.ValidationStatus,
            UsedRegionalFallback: usedRegionalFallback);
    }

    private async Task<CrossSignTranslationResult> BuildFingerspellingResultAsync(
        CrossSignTranslationRequest request,
        SignLocale sourceLocale,
        SignLocale targetLocale,
        string rawWord,
        float[] blendshapesSnapshot,
        CancellationToken cancellationToken)
    {
        string normalizedWord = NormalizeToAsciiLetters(rawWord);
        List<FingerspellingStep> steps = new(normalizedWord.Length);

        foreach (char letter in normalizedWord)
        {
            FingerspellingMap? map = await _repository.GetFingerspellingMapAsync(
                sourceLocale.LanguageCode,
                targetLocale.LanguageCode,
                letter,
                cancellationToken).ConfigureAwait(false);

            string targetPoseKey = map?.TargetPoseKey
                ?? $"{targetLocale.LanguageCode.ToLowerInvariant()}_letter_{char.ToLowerInvariant(letter)}";
            string validationStatus = map?.ValidationStatus ?? LinguisticValidationStatus.PendingValidation;
            string clipUrl = !string.IsNullOrWhiteSpace(map?.AnimationClipUrl)
                ? map.AnimationClipUrl!
                : $"/api/clips/letters/{char.ToLowerInvariant(letter)}.glb?locale={Uri.EscapeDataString(targetLocale.Code)}";

            steps.Add(new FingerspellingStep(
                Letter: letter,
                TargetPoseKey: targetPoseKey,
                AnimationClipUrl: clipUrl,
                ValidationStatus: validationStatus));
        }

        string aggregateValidation = steps.All(static s =>
            string.Equals(s.ValidationStatus, LinguisticValidationStatus.Validated, StringComparison.Ordinal))
            ? LinguisticValidationStatus.Validated
            : LinguisticValidationStatus.PendingValidation;

        var packet = new SignToSignPacketDto
        {
            RoomId = request.RoomId,
            SenderId = request.SenderId,
            TimestampMs = request.TimestampMs,
            SourceLanguage = sourceLocale.Code,
            TargetLanguage = targetLocale.Code,
            ConceptId = FingerspellingConceptId,
            Gloss = normalizedWord,
            DirectionalVector = request.DirectionalVector,
            FingerspellingWord = normalizedWord,
            FaceBlendshapes = blendshapesSnapshot,
        };

        var avatarCommand = new TargetAvatarCommandDto
        {
            CommandId = BuildCommandId(request.RoomId, request.TimestampMs, normalizedWord),
            TimestampMs = request.TimestampMs,
            TargetLanguage = targetLocale.Code,
            ConceptId = FingerspellingConceptId,
            AnimationClipUrl = null,
            FingerspellingFallback = normalizedWord,
            DirectionalVector = request.DirectionalVector,
            CrossFadeSeconds = 0.22f,
            FaceBlendshapes = blendshapesSnapshot,
            SubtitleText = normalizedWord,
        };

        return new CrossSignTranslationResult(
            ConceptId: FingerspellingConceptId,
            Packet: packet,
            AvatarCommand: avatarCommand,
            IsFingerspelled: true,
            FingerspellingSteps: steps,
            SourceValidationStatus: aggregateValidation,
            TargetValidationStatus: aggregateValidation,
            UsedRegionalFallback: false);
    }

    private static string NormalizeToAsciiLetters(string input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);

        string decomposed = input.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(decomposed.Length);

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char upper = char.ToUpperInvariant(ch);
            if (upper is >= 'A' and <= 'Z')
            {
                sb.Append(upper);
            }
        }

        if (sb.Length == 0)
        {
            throw new ArgumentException(
                $"Text '{input}' contains no alphabetical characters A–Z for fingerspelling.",
                nameof(input));
        }

        return sb.ToString();
    }

    private static string BuildCommandId(string roomId, long timestampMs, string suffix)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{roomId}:{timestampMs}:{suffix}");
    }
}
