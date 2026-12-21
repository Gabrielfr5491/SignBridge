using System.Collections.Frozen;
using System.Globalization;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Deterministic, offline rule-based synthesizer converting ordered sign gloss tokens,
/// spatial verb agreement vectors (<c>1S_TO_2S</c>, <c>2S_TO_1S</c>), and ARKit facial expression hints
/// into fluent PT-BR or EN-US sentences across all 40 MVP concepts.
/// </summary>
public static class RuleBasedGlossToSentenceSynthesizer
{
    private static readonly FrozenDictionary<string, string> PortugueseFragments =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GREETING_HELLO"] = "olá",
            ["COURTESY_THANK_YOU"] = "obrigado",
            ["COURTESY_PLEASE"] = "por favor",
            ["COURTESY_SORRY"] = "desculpe",
            ["RESPONSE_YES"] = "sim",
            ["RESPONSE_NO"] = "não",
            ["PRONOUN_I"] = "eu",
            ["PRONOUN_YOU"] = "você",
            ["VERB_WANT"] = "eu quero",
            ["NOUN_WATER"] = "água",
            ["VERB_NEED"] = "eu preciso",
            ["VERB_UNDERSTAND"] = "eu entendo",
            ["VERB_WAIT"] = "por favor, aguarde",
            ["VERB_HELP"] = "preciso de ajuda",
            ["VERB_GIVE"] = "entregar",
            ["VERB_ASK"] = "tenho uma pergunta",
            ["VERB_TELL"] = "quero falar",
            ["SYMPTOM_PAIN"] = "estou com dor",
            ["NOUN_HEAD"] = "cabeça",
            ["NOUN_CHEST"] = "peito",
            ["NOUN_STOMACH"] = "estômago",
            ["NOUN_DOCTOR"] = "médico",
            ["NOUN_HOSPITAL"] = "hospital",
            ["NOUN_MEDICINE"] = "remédio",
            ["URGENCY_EMERGENCY"] = "preciso de ajuda urgente",
            ["STATUS_BETTER"] = "estou melhor",
            ["STATUS_WORSE"] = "estou pior",
            ["NOUN_BATHROOM"] = "preciso ir ao banheiro",
            ["NOUN_FEAR"] = "estou com medo",
            ["ADJ_BAD"] = "não estou bem",
            ["NOUN_VACCINE"] = "preciso da vacina",
            ["NOUN_WILL"] = "eu quero",
            ["NOUN_STUDENT"] = "eu sou estudante",
            ["VERB_KNOW"] = "eu sei",
            ["NOUN_APPLE"] = "maçã",
            ["NUM_FIVE"] = "cinco",
            ["NOUN_NOISE"] = "há muito barulho",
            ["NOUN_HOME"] = "casa",
            ["NOUN_FAMILY"] = "família",
            ["NOUN_WORK"] = "trabalho",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> EnglishFragments =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GREETING_HELLO"] = "hello",
            ["COURTESY_THANK_YOU"] = "thank you",
            ["COURTESY_PLEASE"] = "please",
            ["COURTESY_SORRY"] = "I am sorry",
            ["RESPONSE_YES"] = "yes",
            ["RESPONSE_NO"] = "no",
            ["PRONOUN_I"] = "I",
            ["PRONOUN_YOU"] = "you",
            ["VERB_WANT"] = "I want",
            ["NOUN_WATER"] = "water",
            ["VERB_NEED"] = "I need",
            ["VERB_UNDERSTAND"] = "I understand",
            ["VERB_WAIT"] = "please wait",
            ["VERB_HELP"] = "I need help",
            ["VERB_GIVE"] = "give",
            ["VERB_ASK"] = "I have a question",
            ["VERB_TELL"] = "I want to say",
            ["SYMPTOM_PAIN"] = "I am in pain",
            ["NOUN_HEAD"] = "head",
            ["NOUN_CHEST"] = "chest",
            ["NOUN_STOMACH"] = "stomach",
            ["NOUN_DOCTOR"] = "doctor",
            ["NOUN_HOSPITAL"] = "hospital",
            ["NOUN_MEDICINE"] = "medicine",
            ["URGENCY_EMERGENCY"] = "I need urgent help",
            ["STATUS_BETTER"] = "I feel better",
            ["STATUS_WORSE"] = "I feel worse",
            ["NOUN_BATHROOM"] = "I need the bathroom",
            ["NOUN_FEAR"] = "I am afraid",
            ["ADJ_BAD"] = "I feel bad",
            ["NOUN_VACCINE"] = "I need the vaccine",
            ["NOUN_WILL"] = "I want",
            ["NOUN_STUDENT"] = "I am a student",
            ["VERB_KNOW"] = "I know",
            ["NOUN_APPLE"] = "apple",
            ["NUM_FIVE"] = "five",
            ["NOUN_NOISE"] = "there is too much noise",
            ["NOUN_HOME"] = "home",
            ["NOUN_FAMILY"] = "family",
            ["NOUN_WORK"] = "work",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<(string First, string Second, bool IsEnglish), string> BigramPhrases =
        new Dictionary<(string First, string Second, bool IsEnglish), string>
        {
            [("VERB_WANT", "NOUN_WATER", false)] = "eu quero água",
            [("VERB_WANT", "NOUN_WATER", true)] = "I want water",
            [("VERB_WANT", "NOUN_APPLE", false)] = "eu quero maçã",
            [("VERB_WANT", "NOUN_APPLE", true)] = "I want an apple",
            [("VERB_WANT", "NOUN_MEDICINE", false)] = "eu quero o remédio",
            [("VERB_WANT", "NOUN_MEDICINE", true)] = "I want the medicine",
            [("VERB_WANT", "NOUN_HOME", false)] = "eu quero ir para casa",
            [("VERB_WANT", "NOUN_HOME", true)] = "I want to go home",
            [("VERB_NEED", "NOUN_DOCTOR", false)] = "eu preciso de um médico",
            [("VERB_NEED", "NOUN_DOCTOR", true)] = "I need a doctor",
            [("VERB_NEED", "NOUN_HOSPITAL", false)] = "eu preciso ir ao hospital",
            [("VERB_NEED", "NOUN_HOSPITAL", true)] = "I need to go to the hospital",
            [("VERB_NEED", "NOUN_MEDICINE", false)] = "eu preciso de remédio",
            [("VERB_NEED", "NOUN_MEDICINE", true)] = "I need medicine",
            [("VERB_NEED", "NOUN_WATER", false)] = "eu preciso de água",
            [("VERB_NEED", "NOUN_WATER", true)] = "I need water",
            [("VERB_NEED", "VERB_HELP", false)] = "eu preciso de ajuda",
            [("VERB_NEED", "VERB_HELP", true)] = "I need help",
            [("SYMPTOM_PAIN", "NOUN_HEAD", false)] = "estou com dor de cabeça",
            [("SYMPTOM_PAIN", "NOUN_HEAD", true)] = "I have a headache",
            [("SYMPTOM_PAIN", "NOUN_CHEST", false)] = "estou com dor no peito",
            [("SYMPTOM_PAIN", "NOUN_CHEST", true)] = "I have chest pain",
            [("SYMPTOM_PAIN", "NOUN_STOMACH", false)] = "estou com dor no estômago",
            [("SYMPTOM_PAIN", "NOUN_STOMACH", true)] = "I have a stomachache",
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<(string ConceptId, string DirectionalCode, bool IsEnglish), string> DirectionalVerbs =
        new Dictionary<(string ConceptId, string DirectionalCode, bool IsEnglish), string>
        {
            [("VERB_HELP", DirectionalVerbCodes.FirstToSecond, false)] = "eu te ajudo",
            [("VERB_HELP", DirectionalVerbCodes.FirstToSecond, true)] = "I help you",
            [("VERB_HELP", DirectionalVerbCodes.SecondToFirst, false)] = "você me ajuda",
            [("VERB_HELP", DirectionalVerbCodes.SecondToFirst, true)] = "you help me",
            [("VERB_HELP", DirectionalVerbCodes.LeftToRight, false)] = "ajuda em andamento",
            [("VERB_HELP", DirectionalVerbCodes.LeftToRight, true)] = "mutual help",
            [("VERB_HELP", DirectionalVerbCodes.RightToLeft, false)] = "ajuda em andamento",
            [("VERB_HELP", DirectionalVerbCodes.RightToLeft, true)] = "mutual help",

            [("VERB_GIVE", DirectionalVerbCodes.FirstToSecond, false)] = "eu te entrego",
            [("VERB_GIVE", DirectionalVerbCodes.FirstToSecond, true)] = "I give it to you",
            [("VERB_GIVE", DirectionalVerbCodes.SecondToFirst, false)] = "você me entrega",
            [("VERB_GIVE", DirectionalVerbCodes.SecondToFirst, true)] = "you give it to me",

            [("VERB_ASK", DirectionalVerbCodes.FirstToSecond, false)] = "eu te pergunto",
            [("VERB_ASK", DirectionalVerbCodes.FirstToSecond, true)] = "I ask you",
            [("VERB_ASK", DirectionalVerbCodes.SecondToFirst, false)] = "você me pergunta",
            [("VERB_ASK", DirectionalVerbCodes.SecondToFirst, true)] = "you ask me",

            [("VERB_TELL", DirectionalVerbCodes.FirstToSecond, false)] = "eu te digo",
            [("VERB_TELL", DirectionalVerbCodes.FirstToSecond, true)] = "I tell you",
            [("VERB_TELL", DirectionalVerbCodes.SecondToFirst, false)] = "você me diz",
            [("VERB_TELL", DirectionalVerbCodes.SecondToFirst, true)] = "you tell me",
        }.ToFrozenDictionary();

    /// <summary>
    /// Normalizes a spoken output language code into supported <c>pt-BR</c> or <c>en-US</c>.
    /// </summary>
    public static string NormalizeTargetLanguage(string? targetLanguage)
    {
        if (string.IsNullOrWhiteSpace(targetLanguage))
        {
            return "pt-BR";
        }

        return targetLanguage.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "en-US"
            : "pt-BR";
    }

    /// <summary>
    /// Synthesizes a natural sentence deterministically without external dependencies.
    /// </summary>
    public static GlossToSentenceResult Synthesize(
        GlossToSentenceRequest request,
        string? fallbackReason = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Tokens is null || request.Tokens.Count == 0)
        {
            throw new ArgumentException("At least one gloss token is required.", nameof(request));
        }

        var prepared = GlossGrammaticalReview.Prepare(request);
        if (prepared.ReviewReason is not null)
        {
            return GlossGrammaticalReview.Review(request, prepared.ReviewReason);
        }
        request = prepared.Request;

        SignLocale sourceLocale = SignLocale.Parse(request.SourceSignLocale);
        string targetLanguage = NormalizeTargetLanguage(request.TargetLanguage);
        bool isEnglish = string.Equals(targetLanguage, "en-US", StringComparison.Ordinal);

        List<string> clauses = new(request.Tokens.Count);
        // Scan the full sequence so markers on tokens consumed by a bigram
        // or explicit negation are not accidentally dropped.
        bool isQuestion = request.Tokens.Any(t =>
            (t.FacialExpressionHint ?? "").Contains("QUESTION", StringComparison.OrdinalIgnoreCase));
        bool isUrgent = false;

        int i = 0;
        while (i < request.Tokens.Count)
        {
            GlossTokenInput current = request.Tokens[i];
            string conceptId = (current.ConceptId ?? string.Empty).Trim().ToUpperInvariant();
            string directional = (current.DirectionalVector ?? DirectionalVerbCodes.None).Trim().ToUpperInvariant();
            string facial = (current.FacialExpressionHint ?? string.Empty).Trim().ToUpperInvariant();

            if (facial.Contains("QUESTION", StringComparison.Ordinal))
            {
                isQuestion = true;
            }

            if (string.Equals(conceptId, "URGENCY_EMERGENCY", StringComparison.Ordinal))
            {
                isUrgent = true;
            }

            if (string.Equals(conceptId, "RESPONSE_NO", StringComparison.Ordinal)
                && i + 1 < request.Tokens.Count)
            {
                string nextConceptId = (request.Tokens[i + 1].ConceptId ?? string.Empty).Trim().ToUpperInvariant();
                if (i + 2 < request.Tokens.Count)
                {
                    string thirdConceptId = (request.Tokens[i + 2].ConceptId ?? string.Empty).Trim().ToUpperInvariant();
                    if (BigramPhrases.TryGetValue((nextConceptId, thirdConceptId, isEnglish), out string? negatedBigram))
                    {
                        clauses.Add(NegateClause(negatedBigram, isEnglish));
                        i += 3;
                        continue;
                    }
                }

                if (NextTokenIncludesFirstPersonSubject(request.Tokens[i + 1]))
                {
                    string nextPhrase = ResolveSingleFragment(nextConceptId, request.Tokens[i + 1].Gloss, isEnglish);
                    clauses.Add(NegateClause(nextPhrase, isEnglish));
                    i += 2;
                    continue;
                }
            }

            if (string.Equals(conceptId, "PRONOUN_I", StringComparison.Ordinal)
                && i + 1 < request.Tokens.Count
                && NextTokenIncludesFirstPersonSubject(request.Tokens[i + 1]))
            {
                i++;
                continue;
            }

            if (DirectionalVerbs.TryGetValue((conceptId, directional, isEnglish), out string? directionalPhrase))
            {
                clauses.Add(directionalPhrase);
                i++;
                continue;
            }

            if (i + 1 < request.Tokens.Count)
            {
                string nextConceptId = (request.Tokens[i + 1].ConceptId ?? string.Empty).Trim().ToUpperInvariant();
                if (BigramPhrases.TryGetValue((conceptId, nextConceptId, isEnglish), out string? bigramPhrase))
                {
                    clauses.Add(bigramPhrase);
                    string nextFacial = (request.Tokens[i + 1].FacialExpressionHint ?? string.Empty).Trim().ToUpperInvariant();
                    if (nextFacial.Contains("QUESTION", StringComparison.Ordinal))
                    {
                        isQuestion = true;
                    }
                    if (string.Equals(nextConceptId, "URGENCY_EMERGENCY", StringComparison.Ordinal))
                    {
                        isUrgent = true;
                    }
                    i += 2;
                    continue;
                }
            }

            clauses.Add(ResolveSingleFragment(conceptId, current.Gloss, isEnglish));
            i++;
        }

        string joined = string.Join(' ', clauses).Trim();
        string punctuated = ApplyCapitalizationAndPunctuation(joined, isQuestion, isUrgent);

        return new GlossToSentenceResult(
            Sentence: punctuated,
            TargetLanguage: targetLanguage,
            SourceSignLocale: sourceLocale.Code,
            Engine: GlossToSentenceEngine.RuleBasedFallback,
            UsedFallback: true,
            CacheHit: false,
            FallbackReason: fallbackReason);
    }

    private static string NegateClause(string affirmativeClause, bool isEnglish)
    {
        if (isEnglish)
        {
            if (affirmativeClause.StartsWith("I am ", StringComparison.Ordinal))
            {
                return "I am not " + affirmativeClause["I am ".Length..];
            }

            if (affirmativeClause.StartsWith("I ", StringComparison.Ordinal))
            {
                return "I do not " + affirmativeClause["I ".Length..];
            }

            return "not " + affirmativeClause;
        }

        if (affirmativeClause.StartsWith("eu ", StringComparison.Ordinal))
        {
            return "eu não " + affirmativeClause["eu ".Length..];
        }

        return "não " + affirmativeClause;
    }

    private static bool NextTokenIncludesFirstPersonSubject(GlossTokenInput next)
    {
        string nextConcept = (next.ConceptId ?? string.Empty).Trim().ToUpperInvariant();
        string nextDirection = (next.DirectionalVector ?? DirectionalVerbCodes.None).Trim().ToUpperInvariant();

        if (string.Equals(nextDirection, DirectionalVerbCodes.FirstToSecond, StringComparison.Ordinal))
        {
            return true;
        }

        return nextConcept is "VERB_WANT"
            or "VERB_NEED"
            or "VERB_UNDERSTAND"
            or "VERB_KNOW"
            or "VERB_HELP"
            or "VERB_ASK"
            or "VERB_TELL"
            or "SYMPTOM_PAIN"
            or "STATUS_BETTER"
            or "STATUS_WORSE"
            or "NOUN_WILL"
            or "NOUN_STUDENT";
    }

    private static string ResolveSingleFragment(string conceptId, string rawGloss, bool isEnglish)
    {
        if (string.Equals(conceptId, CrossSignTranslationService.FingerspellingConceptId, StringComparison.Ordinal))
        {
            string cleaned = (rawGloss ?? string.Empty).Trim();
            if (cleaned.Length == 0)
            {
                return string.Empty;
            }

            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned.ToLowerInvariant());
        }

        FrozenDictionary<string, string> lookup = isEnglish ? EnglishFragments : PortugueseFragments;
        if (lookup.TryGetValue(conceptId, out string? fragment))
        {
            return fragment;
        }

        return (rawGloss ?? conceptId).Trim().ToLowerInvariant();
    }

    private static string ApplyCapitalizationAndPunctuation(string text, bool isQuestion, bool isUrgent)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string capitalized = char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
        char last = capitalized[^1];
        if (last is '.' or '?' or '!')
        {
            capitalized = capitalized[..^1];
        }

        char terminator = isQuestion ? '?' : isUrgent ? '!' : '.';
        return capitalized + terminator;
    }
}

