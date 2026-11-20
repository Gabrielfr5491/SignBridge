using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Deterministic, zero-dependency Portuguese/English → sign gloss synthesizer backed by the closed 40-concept MVP catalog.
/// Serves both as the fast offline fallback when Ollama is unavailable and as the ground-truth vocabulary normalizer.
/// </summary>
public static class RuleBasedTextToGlossSynthesizer
{
    private static readonly string[] StopWordValues =
    [
        // PT-BR stopwords
        "O", "A", "OS", "AS", "UM", "UMA", "UNS", "UMAS",
        "DE", "DO", "DA", "DOS", "DAS", "EM", "NO", "NA", "NOS", "NAS",
        "COM", "PARA", "PRA", "PRO", "POR", "E", "QUE", "SE", "AO", "AOS",
        "ESTOU", "ESTA", "ESTAO", "SOU", "TENHO", "TEM", "MEU", "MINHA", "SEU", "SUA", "MUITO", "MAIS",
        // EN-US stopwords
        "THE", "AN", "OF", "TO", "IN", "ON", "AT", "FOR", "WITH", "AND",
        "IS", "AM", "ARE", "WAS", "WERE", "DO", "DOES", "DID", "MY", "YOUR", "HAVE", "HAS", "VERY", "SOME",
    ];

    private static readonly FrozenDictionary<string, string> SingleWordToConcept = BuildSingleWordMap();
    private static readonly FrozenDictionary<string, string> BigramToConcept = BuildBigramMap();
    private static readonly FrozenSet<string> StopWords = StopWordValues.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> DirectionalConceptIds = BuildDirectionalConceptIds();
    private static readonly FrozenDictionary<(string ConceptId, string LanguageCode), string> GlossByConceptAndLanguage = BuildGlossLookup();

    private static readonly FrozenSet<string> FirstPersonSubjectTokens =
        new[] { "EU", "I" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SecondPersonSubjectTokens =
        new[] { "VOCE", "TU", "YOU" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> FirstPersonObjectTokens =
        new[] { "ME", "MIM" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SecondPersonObjectTokens =
        new[] { "TE", "TI", "VOCE", "YOU" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Resolves the canonical provisional gloss for <paramref name="conceptId"/> in <paramref name="locale"/>.
    /// </summary>
    public static string ResolveTargetGloss(string conceptId, SignLocale locale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        string upperId = conceptId.Trim().ToUpperInvariant();

        if (GlossByConceptAndLanguage.TryGetValue((upperId, locale.LanguageCode), out string? gloss))
        {
            return gloss;
        }

        return upperId;
    }

    /// <summary>
    /// Converts natural Portuguese or English text into an ordered sequence of MVP concepts and fingerspelling tokens.
    /// </summary>
    public static TextToGlossResult Synthesize(TextToGlossRequest request, string? fallbackReason = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Text);

        SignLocale targetLocale = SignLocale.Parse(request.TargetSignLocale);
        string sourceLang = NormalizeSourceLanguage(request.SourceLanguage);
        string trimmed = request.Text.Trim();
        bool isQuestion = trimmed.Contains('?', StringComparison.Ordinal);

        string[] rawTokens = TokenizeAsciiUpper(trimmed);
        if (rawTokens.Length == 0)
        {
            throw new ArgumentException("Input text must contain at least one alphabetical token.", nameof(request));
        }

        List<GlossSequenceItem> items = new(rawTokens.Length);
        int i = 0;
        while (i < rawTokens.Length)
        {
            // 1. Directional verb idioms: "eu te ajudo", "voce me ajuda", "i help you", "you help me", "me ajuda", "help me", "te ajudo"
            if (TryMatchDirectionalClause(rawTokens, i, targetLocale, isQuestion, out GlossSequenceItem? directionalItem, out int consumed))
            {
                items.Add(directionalItem!);
                i += consumed;
                continue;
            }

            // 2. Two-word expressions ("por favor", "thank you", "com licenca" etc.)
            if (i + 1 < rawTokens.Length)
            {
                string bigram = $"{rawTokens[i]} {rawTokens[i + 1]}";
                if (BigramToConcept.TryGetValue(bigram, out string? bigramConcept))
                {
                    items.Add(CreateConceptItem(bigramConcept, targetLocale, DirectionalVerbCodes.None, isQuestion));
                    i += 2;
                    continue;
                }
            }

            string token = rawTokens[i];

            // 3. Direct single-word vocabulary lookup
            if (SingleWordToConcept.TryGetValue(token, out string? conceptId))
            {
                items.Add(CreateConceptItem(conceptId, targetLocale, DirectionalVerbCodes.None, isQuestion));
                i++;
                continue;
            }

            // 4. Skip grammatical stopwords / clitics (do not fingerspell articles or prepositions)
            if (StopWords.Contains(token) || FirstPersonObjectTokens.Contains(token) || SecondPersonObjectTokens.Contains(token))
            {
                i++;
                continue;
            }

            // 5. Out-of-vocabulary word or proper noun → manual alphabet fingerspelling
            items.Add(new GlossSequenceItem(
                ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                Gloss: token,
                IsFingerspelling: true,
                FingerspellingWord: token,
                DirectionalVector: DirectionalVerbCodes.None,
                FacialExpressionHint: isQuestion ? "QUESTION_RAISED_BROWS" : "NEUTRAL"));
            i++;
        }

        // If the input consisted solely of stopwords, fingerspell the first token so output is never empty.
        if (items.Count == 0)
        {
            string fallbackToken = rawTokens[0];
            items.Add(new GlossSequenceItem(
                ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                Gloss: fallbackToken,
                IsFingerspelling: true,
                FingerspellingWord: fallbackToken,
                DirectionalVector: DirectionalVerbCodes.None,
                FacialExpressionHint: isQuestion ? "QUESTION_RAISED_BROWS" : "NEUTRAL"));
        }

        return new TextToGlossResult(
            NormalizedInput: CollapseWhitespace(trimmed),
            SourceLanguage: sourceLang,
            TargetSignLocale: targetLocale.Code,
            Items: items,
            Engine: TextToGlossEngine.RuleBasedFallback,
            UsedFallback: true,
            CacheHit: false,
            FallbackReason: fallbackReason);
    }

    internal static string CollapseWhitespace(string input)
    {
        StringBuilder sb = new(input.Length);
        bool previousWasSpace = false;

        foreach (char ch in input.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    sb.Append(' ');
                    previousWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }

        return sb.ToString();
    }

    internal static string NormalizeSourceLanguage(string? sourceLanguage)
    {
        if (string.IsNullOrWhiteSpace(sourceLanguage))
        {
            return "pt-BR";
        }

        string trimmed = sourceLanguage.Trim();
        return trimmed.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "pt-BR";
    }

    internal static string NormalizeToAsciiLettersUpper(string input)
    {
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

        return sb.ToString();
    }

    internal static string InferFacialHint(string conceptId, bool isQuestion)
    {
        if (isQuestion)
        {
            return "QUESTION_RAISED_BROWS";
        }

        return conceptId switch
        {
            "SYMPTOM_PAIN" or "URGENCY_EMERGENCY" or "ADJ_BAD" or "STATUS_WORSE" or "NOUN_FEAR" => "PAIN_BROW_FURROW",
            "RESPONSE_NO" or "COURTESY_SORRY" => "NEGATION_HEAD_SHAKE",
            "GREETING_HELLO" or "COURTESY_THANK_YOU" or "COURTESY_PLEASE" or "STATUS_BETTER" or "RESPONSE_YES" => "POLITE_SMILE",
            _ => "NEUTRAL",
        };
    }

    private static bool TryMatchDirectionalClause(
        string[] tokens,
        int index,
        SignLocale targetLocale,
        bool isQuestion,
        out GlossSequenceItem? item,
        out int consumed)
    {
        item = null;
        consumed = 0;

        // Pattern A (3 tokens): [SUBJ] [CLITIC] [DIR_VERB] -> "EU TE AJUDO" (1S_TO_2S), "VOCE ME AJUDA" (2S_TO_1S)
        if (index + 2 < tokens.Length
            && TryGetDirectionalVerb(tokens[index + 2], out string? verbA))
        {
            if (FirstPersonSubjectTokens.Contains(tokens[index]) && SecondPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbA!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion);
                consumed = 3;
                return true;
            }

            if (SecondPersonSubjectTokens.Contains(tokens[index]) && FirstPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbA!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion);
                consumed = 3;
                return true;
            }
        }

        // Pattern B (3 tokens): [SUBJ] [DIR_VERB] [OBJ] -> "I HELP YOU" / "EU AJUDO VOCE" (1S_TO_2S), "YOU HELP ME" / "VOCE AJUDA EU" (2S_TO_1S)
        if (index + 2 < tokens.Length
            && TryGetDirectionalVerb(tokens[index + 1], out string? verbB))
        {
            if (FirstPersonSubjectTokens.Contains(tokens[index]) && SecondPersonObjectTokens.Contains(tokens[index + 2]))
            {
                item = CreateConceptItem(verbB!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion);
                consumed = 3;
                return true;
            }

            if (SecondPersonSubjectTokens.Contains(tokens[index])
                && (FirstPersonObjectTokens.Contains(tokens[index + 2]) || FirstPersonSubjectTokens.Contains(tokens[index + 2])))
            {
                item = CreateConceptItem(verbB!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion);
                consumed = 3;
                return true;
            }
        }

        // Pattern C (2 tokens): [CLITIC] [DIR_VERB] -> "TE AJUDO" (1S_TO_2S), "ME AJUDA" (2S_TO_1S)
        if (index + 1 < tokens.Length
            && TryGetDirectionalVerb(tokens[index + 1], out string? verbC))
        {
            if (string.Equals(tokens[index], "TE", StringComparison.Ordinal))
            {
                item = CreateConceptItem(verbC!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion);
                consumed = 2;
                return true;
            }

            if (string.Equals(tokens[index], "ME", StringComparison.Ordinal))
            {
                item = CreateConceptItem(verbC!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion);
                consumed = 2;
                return true;
            }
        }

        // Pattern D (2 tokens): [DIR_VERB] [OBJ] -> "AJUDO VOCE" / "HELP YOU" (1S_TO_2S), "HELP ME" / "GIVE ME" (2S_TO_1S)
        if (index + 1 < tokens.Length
            && TryGetDirectionalVerb(tokens[index], out string? verbD))
        {
            if (SecondPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbD!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion);
                consumed = 2;
                return true;
            }

            if (FirstPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbD!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion);
                consumed = 2;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetDirectionalVerb(string token, out string? conceptId)
    {
        if (SingleWordToConcept.TryGetValue(token, out string? candidate) && DirectionalConceptIds.Contains(candidate))
        {
            conceptId = candidate;
            return true;
        }

        conceptId = null;
        return false;
    }

    private static GlossSequenceItem CreateConceptItem(
        string conceptId,
        SignLocale targetLocale,
        string directionalVector,
        bool isQuestion)
    {
        return new GlossSequenceItem(
            ConceptId: conceptId,
            Gloss: ResolveTargetGloss(conceptId, targetLocale),
            IsFingerspelling: false,
            FingerspellingWord: null,
            DirectionalVector: directionalVector,
            FacialExpressionHint: InferFacialHint(conceptId, isQuestion));
    }

    private static string[] TokenizeAsciiUpper(string text)
    {
        string decomposed = text.Normalize(NormalizationForm.FormD);
        List<string> tokens = [];
        StringBuilder current = new();

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char upper = char.ToUpperInvariant(ch);
            if (upper is >= 'A' and <= 'Z')
            {
                current.Append(upper);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return [.. tokens];
    }

    private static FrozenDictionary<(string ConceptId, string LanguageCode), string> BuildGlossLookup()
    {
        Dictionary<(string, string), string> map = new();
        foreach (SignVariant variant in MvpSemanticSeedCatalog.SignVariants)
        {
            (string, string) key = (variant.ConceptId, variant.LanguageCode);
            map.TryAdd(key, variant.Gloss);
        }

        return map.ToFrozenDictionary();
    }

    private static FrozenSet<string> BuildDirectionalConceptIds()
    {
        return MvpSemanticSeedCatalog.Concepts
            .Where(static c => c.IsDirectionalVerb)
            .Select(static c => c.ConceptId)
            .ToFrozenSet(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, string> BuildBigramMap()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["POR FAVOR"] = "COURTESY_PLEASE",
            ["THANK YOU"] = "COURTESY_THANK_YOU",
            ["MUITO OBRIGADO"] = "COURTESY_THANK_YOU",
            ["MUITO OBRIGADA"] = "COURTESY_THANK_YOU",
            ["DESCULPA AI"] = "COURTESY_SORRY",
            ["EXCUSE ME"] = "COURTESY_SORRY",
        }.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, string> BuildSingleWordMap()
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal)
        {
            // 2.1 Saudações e Cortesia
            ["OLA"] = "GREETING_HELLO",
            ["OI"] = "GREETING_HELLO",
            ["HELLO"] = "GREETING_HELLO",
            ["HI"] = "GREETING_HELLO",
            ["OBRIGADO"] = "COURTESY_THANK_YOU",
            ["OBRIGADA"] = "COURTESY_THANK_YOU",
            ["THANKS"] = "COURTESY_THANK_YOU",
            ["THANK"] = "COURTESY_THANK_YOU",
            ["VALEU"] = "COURTESY_THANK_YOU",
            ["PLEASE"] = "COURTESY_PLEASE",
            ["FAVOR"] = "COURTESY_PLEASE",
            ["DESCULPA"] = "COURTESY_SORRY",
            ["DESCULPE"] = "COURTESY_SORRY",
            ["PERDAO"] = "COURTESY_SORRY",
            ["SORRY"] = "COURTESY_SORRY",
            ["SIM"] = "RESPONSE_YES",
            ["YES"] = "RESPONSE_YES",
            ["NAO"] = "RESPONSE_NO",
            ["NO"] = "RESPONSE_NO",
            ["NOT"] = "RESPONSE_NO",

            // 2.2 Pronomes e Núcleo Frasal
            ["EU"] = "PRONOUN_I",
            ["I"] = "PRONOUN_I",
            ["VOCE"] = "PRONOUN_YOU",
            ["TU"] = "PRONOUN_YOU",
            ["YOU"] = "PRONOUN_YOU",
            ["QUERO"] = "VERB_WANT",
            ["QUER"] = "VERB_WANT",
            ["QUERER"] = "VERB_WANT",
            ["QUEREMOS"] = "VERB_WANT",
            ["QUEREM"] = "VERB_WANT",
            ["QUERIA"] = "VERB_WANT",
            ["WANT"] = "VERB_WANT",
            ["WANTS"] = "VERB_WANT",
            ["WANTED"] = "VERB_WANT",
            ["AGUA"] = "NOUN_WATER",
            ["WATER"] = "NOUN_WATER",
            ["PRECISO"] = "VERB_NEED",
            ["PRECISA"] = "VERB_NEED",
            ["PRECISAR"] = "VERB_NEED",
            ["PRECISAMOS"] = "VERB_NEED",
            ["NEED"] = "VERB_NEED",
            ["NEEDS"] = "VERB_NEED",
            ["ENTENDO"] = "VERB_UNDERSTAND",
            ["ENTENDE"] = "VERB_UNDERSTAND",
            ["ENTENDER"] = "VERB_UNDERSTAND",
            ["ENTENDI"] = "VERB_UNDERSTAND",
            ["UNDERSTAND"] = "VERB_UNDERSTAND",
            ["UNDERSTOOD"] = "VERB_UNDERSTAND",
            ["ESPERO"] = "VERB_WAIT",
            ["ESPERA"] = "VERB_WAIT",
            ["ESPERE"] = "VERB_WAIT",
            ["ESPERAR"] = "VERB_WAIT",
            ["AGUARDE"] = "VERB_WAIT",
            ["WAIT"] = "VERB_WAIT",
            ["WAITING"] = "VERB_WAIT",

            // 2.3 Verbos Direcionais
            ["AJUDO"] = "VERB_HELP",
            ["AJUDA"] = "VERB_HELP",
            ["AJUDE"] = "VERB_HELP",
            ["AJUDAR"] = "VERB_HELP",
            ["HELP"] = "VERB_HELP",
            ["HELPS"] = "VERB_HELP",
            ["HELPING"] = "VERB_HELP",
            ["DOU"] = "VERB_GIVE",
            ["DAR"] = "VERB_GIVE",
            ["GIVE"] = "VERB_GIVE",
            ["GIVES"] = "VERB_GIVE",
            ["PERGUNTO"] = "VERB_ASK",
            ["PERGUNTA"] = "VERB_ASK",
            ["PERGUNTAR"] = "VERB_ASK",
            ["ASK"] = "VERB_ASK",
            ["ASKS"] = "VERB_ASK",
            ["AVISO"] = "VERB_TELL",
            ["AVISA"] = "VERB_TELL",
            ["AVISAR"] = "VERB_TELL",
            ["DIGO"] = "VERB_TELL",
            ["DIZ"] = "VERB_TELL",
            ["DIZER"] = "VERB_TELL",
            ["TELL"] = "VERB_TELL",
            ["TELLS"] = "VERB_TELL",

            // 2.4 Apoio à Triagem Médica
            ["DOR"] = "SYMPTOM_PAIN",
            ["DORES"] = "SYMPTOM_PAIN",
            ["DOENDO"] = "SYMPTOM_PAIN",
            ["DOI"] = "SYMPTOM_PAIN",
            ["PAIN"] = "SYMPTOM_PAIN",
            ["HURT"] = "SYMPTOM_PAIN",
            ["HURTS"] = "SYMPTOM_PAIN",
            ["ACHE"] = "SYMPTOM_PAIN",
            ["CABECA"] = "NOUN_HEAD",
            ["HEAD"] = "NOUN_HEAD",
            ["TORAX"] = "NOUN_CHEST",
            ["PEITO"] = "NOUN_CHEST",
            ["CHEST"] = "NOUN_CHEST",
            ["ABDOMEN"] = "NOUN_STOMACH",
            ["BARRIGA"] = "NOUN_STOMACH",
            ["ESTOMAGO"] = "NOUN_STOMACH",
            ["STOMACH"] = "NOUN_STOMACH",
            ["MEDICO"] = "NOUN_DOCTOR",
            ["MEDICA"] = "NOUN_DOCTOR",
            ["DOUTOR"] = "NOUN_DOCTOR",
            ["DOUTORA"] = "NOUN_DOCTOR",
            ["DOCTOR"] = "NOUN_DOCTOR",
            ["HOSPITAL"] = "NOUN_HOSPITAL",
            ["REMEDIO"] = "NOUN_MEDICINE",
            ["MEDICAMENTO"] = "NOUN_MEDICINE",
            ["MEDICINE"] = "NOUN_MEDICINE",
            ["EMERGENCIA"] = "URGENCY_EMERGENCY",
            ["URGENCIA"] = "URGENCY_EMERGENCY",
            ["EMERGENCY"] = "URGENCY_EMERGENCY",
            ["MELHOR"] = "STATUS_BETTER",
            ["BETTER"] = "STATUS_BETTER",
            ["PIOR"] = "STATUS_WORSE",
            ["WORSE"] = "STATUS_WORSE",

            // 2.5 Interseção MINDS-Libras
            ["BANHEIRO"] = "NOUN_BATHROOM",
            ["BATHROOM"] = "NOUN_BATHROOM",
            ["RESTROOM"] = "NOUN_BATHROOM",
            ["MEDO"] = "NOUN_FEAR",
            ["FEAR"] = "NOUN_FEAR",
            ["AFRAID"] = "NOUN_FEAR",
            ["RUIM"] = "ADJ_BAD",
            ["BAD"] = "ADJ_BAD",
            ["VACINA"] = "NOUN_VACCINE",
            ["VACCINE"] = "NOUN_VACCINE",
            ["VONTADE"] = "NOUN_WILL",
            ["WILL"] = "NOUN_WILL",
            ["DESIRE"] = "NOUN_WILL",
            ["ALUNO"] = "NOUN_STUDENT",
            ["ALUNA"] = "NOUN_STUDENT",
            ["ESTUDANTE"] = "NOUN_STUDENT",
            ["STUDENT"] = "NOUN_STUDENT",
            ["CONHECO"] = "VERB_KNOW",
            ["CONHECE"] = "VERB_KNOW",
            ["CONHECER"] = "VERB_KNOW",
            ["SEI"] = "VERB_KNOW",
            ["SABER"] = "VERB_KNOW",
            ["KNOW"] = "VERB_KNOW",
            ["KNOWS"] = "VERB_KNOW",
            ["MACA"] = "NOUN_APPLE",
            ["APPLE"] = "NOUN_APPLE",
            ["CINCO"] = "NUM_FIVE",
            ["FIVE"] = "NUM_FIVE",
            ["BARULHO"] = "NOUN_NOISE",
            ["NOISE"] = "NOUN_NOISE",

            // 2.6 Conceitos Cotidianos / Regionalismos
            ["CASA"] = "NOUN_HOME",
            ["HOME"] = "NOUN_HOME",
            ["HOUSE"] = "NOUN_HOME",
            ["FAMILIA"] = "NOUN_FAMILY",
            ["FAMILY"] = "NOUN_FAMILY",
            ["TRABALHO"] = "NOUN_WORK",
            ["TRABALHAR"] = "NOUN_WORK",
            ["WORK"] = "NOUN_WORK",
        };

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
