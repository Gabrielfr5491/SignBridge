using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Deterministic Portuguese/English → sign gloss synthesizer. Portuguese → Libras uses the avatar's sign dictionary
/// (<see cref="LibrasLexicon"/>); the other directions are limited to the closed 40-concept MVP catalog.
/// Serves both as the fast offline fallback when Ollama is unavailable and as the ground-truth vocabulary normalizer.
/// </summary>
public static class RuleBasedTextToGlossSynthesizer
{
    private static readonly string[] StopWordValues =
    [
        // PT-BR stopwords
        "O", "A", "OS", "AS", "UM", "UMA", "UNS", "UMAS",
        "DE", "DO", "DA", "DOS", "DAS", "EM", "NO", "NA", "NOS", "NAS",
        "COM", "PARA", "PRA", "PRO", "POR", "E", "QUE", "SE", "AO", "AOS", "PELA", "PELO",
        "ESTOU", "ESTA", "ESTAO", "ESTAVA", "ESTAMOS", "SOU", "TENHO", "TEM", "TER",
        "VOU", "VAI", "VAMOS", "FOI", "SER", "ERA", "FICA", "FICAR",
        "MEU", "MINHA", "MEUS", "MINHAS", "SEU", "SUA", "SEUS", "SUAS",
        "MUITO", "MAIS", "ISSO", "ISTO", "AQUI", "ALI", "LA", "JA", "AINDA", "TAMBEM",
        "COMO", "QUANDO", "ONDE", "QUAL", "QUEM", "PORQUE", "MAS", "OU", "IR", "HA", "UM",
        "PODE", "PODERIA", "POSSO", "POUCO",
        // EN-US stopwords
        "THE", "AN", "OF", "TO", "IN", "ON", "AT", "FOR", "WITH", "AND", "OR", "BUT",
        "IS", "AM", "ARE", "WAS", "WERE", "BE", "BEEN", "DO", "DOES", "DID",
        "MY", "YOUR", "OUR", "THEIR", "THIS", "THAT", "HERE", "THERE",
        "HAVE", "HAS", "HAD", "VERY", "SOME", "GO", "WANTED", "WHERE", "WHO", "WHAT", "WHEN", "HOW",
    ];

    public const string PreservedTextConceptId = "PRESERVED_TEXT";
    public const string UncoveredTextConceptId = "UNCOVERED_TEXT";

    private static readonly FrozenSet<string> WhQuestionTokens =
        new[] { "ONDE", "QUEM", "QUAL", "COMO", "QUANDO", "WHERE", "WHO", "WHAT", "WHEN", "HOW", "WHY" }
            .ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> PlaceNames =
        new[] { "BRASIL", "BAHIA", "SALVADOR" }
            .ToFrozenSet(StringComparer.Ordinal);

    // Function words that Libras does sign. The other stopwords (articles, prepositions, "ser", "estar") have no sign.
    private static readonly FrozenSet<string> SignedFunctionWords =
        new[]
        {
            "MEU", "MINHA", "MEUS", "MINHAS", "SEU", "SUA", "SEUS", "SUAS", "MUITO", "MAIS", "ISSO", "ISTO",
            "AQUI", "ALI", "LA", "JA", "AINDA", "TAMBEM", "COMO", "QUANDO", "ONDE", "QUAL", "QUEM", "PORQUE", "MAS", "OU",
            "PODE", "PODERIA", "POSSO", "POUCO", "TENHO", "TEM", "TER", "VOU", "VAI", "VAMOS", "IR",
        }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> PossessiveTokens =
        new[] { "MEU", "MINHA", "MEUS", "MINHAS", "SEU", "SUA", "SEUS", "SUAS" }.ToFrozenSet(StringComparer.Ordinal);

    // "Tenho dor" is signed EU DOR, and "tem que ir" has no TER either.
    private static readonly FrozenSet<string> HaveTokens =
        new[] { "TENHO", "TEM", "TER", "TEMOS", "TINHA", "TIVE" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> StatesWithoutHave =
        new[]
        {
            "QUE", "DOR", "DORES", "FEBRE", "MEDO", "FOME", "SEDE", "SONO", "FRIO", "CALOR", "TOSSE", "VONTADE", "SAUDADE",
            "PRESSA", "RAIVA", "CIUME", "CIUMES", "VERGONHA", "CERTEZA", "ALERGIA", "TONTURA", "ENJOO", "NAUSEA", "GRIPE",
        }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> GoTokens =
        new[] { "VOU", "VAI", "VAMOS", "VAO", "IR", "IA" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> WentTokens =
        new[] { "FOI", "FUI", "FORAM", "FOMOS" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> DestinationTokens =
        new[] { "A", "AO", "AOS", "AS", "PARA", "PRA", "PRO", "NO", "NA", "EMBORA" }.ToFrozenSet(StringComparer.Ordinal);

    // Names that are also ordinary words: in the middle of a sentence and capitalised, they are spelled.
    private static readonly FrozenSet<string> NamesThatAreWords =
        new[]
        {
            "ROSA", "CLARA", "VITORIA", "ESTRELA", "GLORIA", "LUZ", "SANTOS", "LIMA", "COSTA", "ROCHA", "PINTO", "LEAO", "NEVES",
            "CRUZ", "REIS", "RAMOS", "CAMPOS", "BARROS", "MACHADO", "PRATA", "FLORES", "SERRA", "VALE", "LEITE",
        }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> PeopleNames =
        new[] { "GABRIEL", "MARIA", "JOAO", "ANA", "LUCAS", "PEDRO", "PAULO" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> AnimateRoleTerms =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["IRMA"] = "IRMA",
            ["IRMAO"] = "IRMAO",
            ["MAE"] = "MAE",
            ["PAI"] = "PAI",
            ["FILHO"] = "FILHO",
            ["FILHA"] = "FILHA",
            ["ALUNO"] = "ALUNO",
            ["ALUNA"] = "ALUNA",
            ["MEDICO"] = "MEDICO",
            ["MEDICA"] = "MEDICA",
            ["SISTER"] = "SISTER",
            ["BROTHER"] = "BROTHER",
            ["MOTHER"] = "MOTHER",
            ["FATHER"] = "FATHER",
            ["STUDENT"] = "STUDENT",
            ["DOCTOR"] = "DOCTOR",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> NegationTriggerTokens =
        new[] { "NAO", "NUNCA", "NOT", "NEVER" }.ToFrozenSet(StringComparer.Ordinal);

    private sealed record RichToken(
        string OriginalSurface,
        string AsciiUpper,
        bool IsCapitalized,
        bool IsSentenceStart,
        bool HasDigits);

    private sealed record AmbiguityRule(
        string Term,
        string Question,
        AmbiguitySense[] Senses)
    {
        public AmbiguityOption[] Options { get; } = Senses.Select(static s => s.Option).ToArray();
    }

    private sealed record AmbiguitySense(AmbiguityOption Option, string SignName, string[] Cues);

    private static readonly AmbiguityRule[] AmbiguityRules =
    [
        new AmbiguityRule(
            Term: "BANCO",
            Question: "Banco financeiro ou banco para sentar?",
            Senses:
            [
                new AmbiguitySense(
                    new AmbiguityOption("BANK_FINANCE", "Banco financeiro (agência / caixa)", "BANK_FINANCE", true),
                    "BANCO&DINHEIRO",
                    ["FINANCEIRO", "DINHEIRO", "CAIXA", "CONTA", "PAGAR", "AGENCIA"]),
                new AmbiguitySense(
                    new AmbiguityOption("BANK_SEAT", "Banco para sentar (assento no campus)", "BANK_SEAT", true),
                    "BANCO&SENTAR",
                    ["SENTAR", "PRACA", "JARDIM", "DESCANSAR", "MADEIRA"]),
            ]),
        new AmbiguityRule(
            Term: "MANGA",
            Question: "Manga fruta ou manga de camisa?",
            Senses:
            [
                new AmbiguitySense(
                    new AmbiguityOption("MANGA_FRUIT", "Manga (fruta)", "MANGA_FRUIT", true),
                    "MANGA&FRUTA",
                    ["FRUTA", "COMER", "SUCO", "DOCE"]),
                new AmbiguitySense(
                    new AmbiguityOption("MANGA_SLEEVE", "Manga (da camisa)", "MANGA_SLEEVE", true),
                    "MANGA&ROUPA",
                    ["CAMISA", "ROUPA", "BLUSA", "BRACO"]),
            ]),
        new AmbiguityRule(
            Term: "PONTO",
            Question: "Ponto de ônibus ou ponto na nota?",
            Senses:
            [
                new AmbiguitySense(
                    new AmbiguityOption("PONTO_BUS", "Ponto de ônibus", "PONTO_BUS", true),
                    "PONTO&ÔNIBUS",
                    ["ONIBUS", "PARADA", "TRANSPORTE"]),
                new AmbiguitySense(
                    new AmbiguityOption("PONTO_GRADE", "Ponto na nota / avaliação", "PONTO_GRADE", true),
                    "PONTO&AVALIAÇÃO",
                    ["NOTA", "PROVA", "AULA"]),
            ]),
    ];

    private static readonly FrozenDictionary<string, string> SingleWordToConcept = BuildSingleWordMap();
    private static readonly FrozenDictionary<string, string> BigramToConcept = BuildBigramMap();
    private static readonly FrozenDictionary<string, string> TrigramToConcept = BuildTrigramMap();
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
    /// Converts natural Portuguese or English text into an ordered sequence of MVP concepts, fingerspelling, or preserved uncovered spans.
    /// </summary>
    public static TextToGlossResult Synthesize(TextToGlossRequest request, string? fallbackReason = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Text);

        SignLocale targetLocale = SignLocale.Parse(request.TargetSignLocale);
        string sourceLang = NormalizeSourceLanguage(request.SourceLanguage);
        string trimmed = request.Text.Trim();

        RichToken[] richTokens = TokenizeRich(trimmed);
        if (richTokens.Length == 0)
        {
            throw new ArgumentException("Input text must contain at least one alphabetical or numeric token.", nameof(request));
        }

        string[] rawTokens = richTokens.Select(static t => t.AsciiUpper).ToArray();
        LibrasLexicon? lexicon = string.Equals(targetLocale.LanguageCode, SignLocale.Libras, StringComparison.Ordinal)
            && string.Equals(sourceLang, "pt-BR", StringComparison.Ordinal)
                ? LibrasLexicon.Default
                : null;
        bool isWhQuestion = rawTokens.Any(WhQuestionTokens.Contains);
        string questionHint = lexicon is not null ? LibrasFace.OfMessage(trimmed)
            : isWhQuestion && string.Equals(targetLocale.LanguageCode, SignLocale.Asl, StringComparison.Ordinal) ? "ASL_WH_FURROWED_BROWS"
            : LibrasFace.RaisedBrows;
        bool isQuestion = lexicon is not null
            ? questionHint != LibrasFace.Neutral
            : trimmed.Contains('?', StringComparison.Ordinal) || isWhQuestion;

        if (string.IsNullOrWhiteSpace(request.DisambiguationChoice))
        {
            AmbiguityRule? matchingAmbiguity = FindUnresolvedAmbiguity(rawTokens);
            if (matchingAmbiguity is not null)
            {
                return new TextToGlossResult(
                    NormalizedInput: CollapseWhitespace(trimmed),
                    SourceLanguage: sourceLang,
                    TargetSignLocale: targetLocale.Code,
                    Items: [],
                    Engine: TextToGlossEngine.RuleBasedFallback,
                    UsedFallback: true,
                    CacheHit: false,
                    FallbackReason: fallbackReason,
                    Ambiguity: new AmbiguityPrompt(
                        matchingAmbiguity.Term.ToLowerInvariant(),
                        matchingAmbiguity.Question,
                        matchingAmbiguity.Options),
                    CoverageStatus: PhraseCoverageStatuses.Ambiguous,
                    UntranslatedSpans: [matchingAmbiguity.Term.ToLowerInvariant()]);
            }
        }

        List<GlossSequenceItem> items = new(richTokens.Length);
        List<string> untranslatedSpans = [];
        int i = 0;
        while (i < richTokens.Length)
        {
            RichToken currentRich = richTokens[i];
            string token = currentRich.AsciiUpper;

            // 0a. Preserve numbers and times/schedules (e.g. "14h", "15h", "14:30", "204")
            if (currentRich.HasDigits)
            {
                if (lexicon is not null && token.All(char.IsAsciiDigit))
                {
                    items.AddRange(token.Select(digit =>
                        CreateSignItem(digit.ToString(), currentRich, digit == '5' ? "NUM_FIVE" : null, targetLocale, isQuestion, questionHint)));
                }
                else if (string.Equals(token, "5", StringComparison.Ordinal))
                {
                    items.Add(CreateConceptItem("NUM_FIVE", targetLocale, DirectionalVerbCodes.None, isQuestion, questionHint));
                }
                else
                {
                    items.Add(new GlossSequenceItem(
                        ConceptId: PreservedTextConceptId,
                        Gloss: currentRich.OriginalSurface,
                        IsFingerspelling: false,
                        FingerspellingWord: null,
                        DirectionalVector: DirectionalVerbCodes.None,
                        FacialExpressionHint: "NEUTRAL",
                        TokenKind: TokenCoverageKinds.PreservedNumberTime,
                        PreservedSurfaceText: currentRich.OriginalSurface));
                    untranslatedSpans.Add(currentRich.OriginalSurface);
                }
                i++;
                continue;
            }

            // 0b. Polysemous term whose sense is known, by the user's choice or by another word of the sentence
            if (ResolveAmbiguousSense(token, rawTokens, request.DisambiguationChoice) is { } sense)
            {
                if (lexicon is not null)
                {
                    items.Add(CreateSignItem(sense.SignName, currentRich, null, targetLocale, isQuestion, questionHint) with
                    {
                        Gloss = sense.Option.Label,
                    });
                }
                else
                {
                    items.Add(CreateUncoveredItem(sense.Option.Label));
                    untranslatedSpans.Add(sense.Option.Label);
                }
                i++;
                continue;
            }

            // 1a. 3rd-person agent/patient directional verb clause: e.g. "Minha irmã ajuda meu irmão"
            if (TryMatchThirdPersonDirectionalClause(
                    richTokens,
                    i,
                    targetLocale,
                    lexicon,
                    isQuestion,
                    questionHint,
                    out List<GlossSequenceItem>? roleItems,
                    out int roleConsumed))
            {
                items.AddRange(roleItems!);
                i += roleConsumed;
                continue;
            }

            // 1b. Directional verb idioms: "eu te ajudo", "voce me ajuda", "i help you", "you help me", "me ajuda", "help me", "te ajudo"
            if (TryMatchDirectionalClause(rawTokens, i, targetLocale, isQuestion, questionHint, out GlossSequenceItem? directionalItem, out int consumed))
            {
                items.Add(directionalItem!);
                i += consumed;
                continue;
            }

            // 1c. Everyday Portuguese through the Libras sign dictionary
            if (lexicon is not null)
            {
                if (lexicon.FindExpression(rawTokens, i) is { } expression)
                {
                    BigramToConcept.TryGetValue(string.Join(' ', rawTokens, i, expression.Length), out string? expressionConcept);
                    items.Add(CreateSignItem(expression.Sign, currentRich, expressionConcept, targetLocale, isQuestion, questionHint) with
                    {
                        PreservedSurfaceText = string.Join(' ', richTokens.Skip(i).Take(expression.Length).Select(static t => t.OriginalSurface)),
                    });
                    i += expression.Length;
                    continue;
                }

                if (!IsSpelledName(currentRich.OriginalSurface, currentRich.IsSentenceStart))
                {
                    if (IsUnsignedInLibras(richTokens, i, lexicon))
                    {
                        i++;
                        continue;
                    }

                    if (lexicon.FindWord(currentRich.OriginalSurface, token) is { } signName)
                    {
                        SingleWordToConcept.TryGetValue(token, out string? wordConcept);
                        items.Add(CreateSignItem(signName, currentRich, wordConcept, targetLocale, isQuestion, questionHint));
                        i++;
                        continue;
                    }
                }
            }

            // 2. Multi-word idioms (3-word and 2-word expressions)
            if (i + 2 < rawTokens.Length)
            {
                string trigram = $"{rawTokens[i]} {rawTokens[i + 1]} {rawTokens[i + 2]}";
                if (TrigramToConcept.TryGetValue(trigram, out string? trigramConcept))
                {
                    items.Add(CreateConceptItem(trigramConcept, targetLocale, DirectionalVerbCodes.None, isQuestion, questionHint));
                    i += 3;
                    continue;
                }
            }

            if (i + 1 < rawTokens.Length)
            {
                string bigram = $"{rawTokens[i]} {rawTokens[i + 1]}";
                if (BigramToConcept.TryGetValue(bigram, out string? bigramConcept))
                {
                    items.Add(CreateConceptItem(bigramConcept, targetLocale, DirectionalVerbCodes.None, isQuestion, questionHint));
                    i += 2;
                    continue;
                }
            }

            // Disambiguate Portuguese contraction "no" (em + o) from English negation "no"
            if (string.Equals(token, "NO", StringComparison.Ordinal)
                && !string.Equals(sourceLang, "en-US", StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            // 3. Direct single-word vocabulary lookup
            if (SingleWordToConcept.TryGetValue(token, out string? conceptId))
            {
                // Avoid duplicate consecutive NOUN_STUDENT in phrases like "aluno ... aula"
                if (string.Equals(conceptId, "NOUN_STUDENT", StringComparison.Ordinal)
                    && string.Equals(token, "AULA", StringComparison.Ordinal)
                    && items.Any(static x => x.ConceptId == "NOUN_STUDENT"))
                {
                    i++;
                    continue;
                }

                items.Add(CreateConceptItem(conceptId, targetLocale, DirectionalVerbCodes.None, isQuestion, questionHint));
                i++;
                continue;
            }

            // A question expression carries meaning that the facial question cue alone
            // cannot recover (where vs. when vs. who). If no concept or idiom matched
            // it, keep it explicitly untranslated instead of marking the output covered.
            if (WhQuestionTokens.Contains(token))
            {
                items.Add(CreateUncoveredItem(currentRich.OriginalSurface));
                untranslatedSpans.Add(currentRich.OriginalSurface);
                i++;
                continue;
            }

            // 4. Skip grammatical stopwords / clitics (do not fingerspell articles or prepositions)
            if (StopWords.Contains(token) || FirstPersonObjectTokens.Contains(token) || SecondPersonObjectTokens.Contains(token))
            {
                i++;
                continue;
            }

            // 5. Proper nouns → fingerspelling; uncovered common words → explicit untranslated text
            bool isProperNoun = (!currentRich.IsSentenceStart && currentRich.IsCapitalized)
                || PlaceNames.Contains(token)
                || PeopleNames.Contains(token);

            if (isProperNoun && token.Length > 0)
            {
                items.Add(new GlossSequenceItem(
                    ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                    Gloss: token,
                    IsFingerspelling: true,
                    FingerspellingWord: token,
                    DirectionalVector: DirectionalVerbCodes.None,
                    FacialExpressionHint: isQuestion ? questionHint : "NEUTRAL",
                    TokenKind: TokenCoverageKinds.FingerspellingName,
                    PreservedSurfaceText: currentRich.OriginalSurface));
            }
            else
            {
                items.Add(CreateUncoveredItem(currentRich.OriginalSurface));
                untranslatedSpans.Add(currentRich.OriginalSurface);
            }
            i++;
        }

        // Propagate negation facial grammar and apply ASL-specific grammar order when targeting ASL.
        ApplyNegationAndLocaleGrammar(items, targetLocale, isWhQuestion, rawTokens);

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
                FacialExpressionHint: isQuestion ? questionHint : "NEUTRAL",
                TokenKind: TokenCoverageKinds.FingerspellingName,
                PreservedSurfaceText: richTokens[0].OriginalSurface));
        }

        bool hasPlayable = items.Any(static x =>
            x.TokenKind is TokenCoverageKinds.Sign or TokenCoverageKinds.FingerspellingName);
        string coverageStatus = untranslatedSpans.Count == 0
            ? PhraseCoverageStatuses.Covered
            : hasPlayable
                ? PhraseCoverageStatuses.Partial
                : PhraseCoverageStatuses.Uncovered;

        return new TextToGlossResult(
            NormalizedInput: CollapseWhitespace(trimmed),
            SourceLanguage: sourceLang,
            TargetSignLocale: targetLocale.Code,
            Items: items,
            Engine: TextToGlossEngine.RuleBasedFallback,
            UsedFallback: true,
            CacheHit: false,
            FallbackReason: fallbackReason,
            Ambiguity: null,
            CoverageStatus: coverageStatus,
            UntranslatedSpans: untranslatedSpans);
    }

    internal static bool HasUncoveredQuestionWord(TextToGlossResult result) =>
        result.UntranslatedSpans?.Any(span => WhQuestionTokens.Contains(NormalizeToAsciiLettersUpper(span))) == true;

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

    internal static string InferFacialHint(string conceptId, bool isQuestion, string questionHint = "QUESTION_RAISED_BROWS")
    {
        if (isQuestion)
        {
            return questionHint;
        }

        return conceptId switch
        {
            "SYMPTOM_PAIN" or "URGENCY_EMERGENCY" or "ADJ_BAD" or "STATUS_WORSE" or "NOUN_FEAR" => "PAIN_BROW_FURROW",
            "RESPONSE_NO" or "COURTESY_SORRY" => "NEGATION_HEAD_SHAKE",
            "GREETING_HELLO" or "COURTESY_THANK_YOU" or "COURTESY_PLEASE" or "STATUS_BETTER" or "RESPONSE_YES" => "POLITE_SMILE",
            _ => "NEUTRAL",
        };
    }

    private static AmbiguityRule? FindUnresolvedAmbiguity(string[] rawTokens)
    {
        foreach (AmbiguityRule rule in AmbiguityRules)
        {
            if (!rawTokens.Contains(rule.Term, StringComparer.Ordinal))
            {
                continue;
            }

            if (!rule.Senses.Any(sense => sense.Cues.Any(cue => rawTokens.Contains(cue, StringComparer.Ordinal))))
            {
                return rule;
            }
        }

        return null;
    }

    private static AmbiguitySense? ResolveAmbiguousSense(string token, string[] rawTokens, string? disambiguationChoice)
    {
        AmbiguityRule? rule = AmbiguityRules.FirstOrDefault(r => string.Equals(r.Term, token, StringComparison.Ordinal));
        if (rule is null)
        {
            return null;
        }

        string? choice = disambiguationChoice?.Trim();
        return rule.Senses.FirstOrDefault(s => string.Equals(s.Option.Id, choice, StringComparison.OrdinalIgnoreCase))
            ?? rule.Senses.FirstOrDefault(s => s.Cues.Any(cue => rawTokens.Contains(cue, StringComparer.Ordinal)));
    }

    /// <summary>
    /// Tells the sign and the label of a word with several senses, when the person chose one or the message makes it clear.
    /// </summary>
    internal static Func<string, (string SignName, string Label)?> SensesOf(string message, string? disambiguationChoice)
    {
        string[] words = [.. TokenizeRich(message).Select(static token => token.AsciiUpper)];
        return word => ResolveAmbiguousSense(NormalizeToAsciiLettersUpper(word), words, disambiguationChoice) is { } sense
            ? (sense.SignName, sense.Option.Label)
            : null;
    }

    /// <summary>A name that is also an ordinary word, or a very common one, has to be spelled.</summary>
    internal static bool IsSpelledName(string word, bool isSentenceStart)
    {
        string letters = NormalizeToAsciiLettersUpper(word);
        return PeopleNames.Contains(letters) || (char.IsUpper(word[0]) && !isSentenceStart && NamesThatAreWords.Contains(letters));
    }

    /// <summary>A word without a sign: a name is spelled, and any other stays as text.</summary>
    internal static GlossSequenceItem CreateWordItem(string word, bool isSentenceStart, string facialHint)
    {
        string letters = NormalizeToAsciiLettersUpper(word);
        bool isName = (char.IsUpper(word[0]) && (!isSentenceStart || (word.Length > 1 && word.All(char.IsUpper))))
            || PlaceNames.Contains(letters)
            || PeopleNames.Contains(letters);
        return !isName || letters.Length == 0
            ? CreateUncoveredItem(word)
            : new GlossSequenceItem(
                ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                Gloss: letters,
                IsFingerspelling: true,
                FingerspellingWord: letters,
                FacialExpressionHint: facialHint,
                TokenKind: TokenCoverageKinds.FingerspellingName,
                PreservedSurfaceText: word);
    }

    /// <summary>Words of the Portuguese sentence that Libras leaves out.</summary>
    private static bool IsUnsignedInLibras(RichToken[] tokens, int index, LibrasLexicon lexicon)
    {
        RichToken token = tokens[index];
        string word = token.AsciiUpper;
        string? next = index + 1 < tokens.Length ? tokens[index + 1].AsciiUpper : null;

        if (HaveTokens.Contains(word))
        {
            return next is not null && StatesWithoutHave.Contains(next);
        }

        if (GoTokens.Contains(word))
        {
            // "Vou comprar" is only COMPRAR; "vou ao mercado" keeps IR.
            return next is { Length: > 2 }
                && next[^1] == 'R'
                && next[^2] is 'A' or 'E' or 'I'
                && string.Equals(lexicon.FindWord(tokens[index + 1].OriginalSurface, next), tokens[index + 1].OriginalSurface, StringComparison.OrdinalIgnoreCase);
        }

        if (WentTokens.Contains(word))
        {
            // "Foi" is only a sign when it means "went".
            return next is null || !DestinationTokens.Contains(next);
        }

        if (SignedFunctionWords.Contains(word) || !StopWords.Contains(word))
        {
            return false;
        }

        // "nos" is dropped but "nós" is a sign; "da" is dropped but "dá" is a verb.
        bool isAccented = !string.Equals(token.OriginalSurface, word, StringComparison.OrdinalIgnoreCase);
        return !isAccented || lexicon.FindExactWord(token.OriginalSurface) is null;
    }

    private static GlossSequenceItem CreateUncoveredItem(string surface) => new(
        ConceptId: UncoveredTextConceptId,
        Gloss: surface,
        IsFingerspelling: false,
        FingerspellingWord: null,
        DirectionalVector: DirectionalVerbCodes.None,
        FacialExpressionHint: "NEUTRAL",
        TokenKind: TokenCoverageKinds.UncoveredText,
        PreservedSurfaceText: surface);

    /// <summary>
    /// Item for a dictionary sign. When it is the concept's own sign the item stays a plain concept, so its reviewed gloss
    /// and validation status still apply.
    /// </summary>
    private static GlossSequenceItem CreateSignItem(
        string signName,
        RichToken source,
        string? conceptId,
        SignLocale targetLocale,
        bool isQuestion,
        string questionHint)
    {
        string gloss = signName.Split('&')[0].Replace('_', ' ');
        if (conceptId is not null
            && string.Equals(NormalizeToAsciiLettersUpper(ResolveTargetGloss(conceptId, targetLocale)), NormalizeToAsciiLettersUpper(gloss), StringComparison.Ordinal))
        {
            return CreateConceptItem(conceptId, targetLocale, DirectionalVerbCodes.None, isQuestion, questionHint);
        }

        return new GlossSequenceItem(
            ConceptId: conceptId ?? $"SIGN_{(char.IsAsciiDigit(signName[0]) ? signName : NormalizeToAsciiLettersUpper(signName))}",
            Gloss: gloss,
            IsFingerspelling: false,
            FingerspellingWord: null,
            FacialExpressionHint: conceptId is null
                ? (isQuestion ? questionHint : "NEUTRAL")
                : InferFacialHint(conceptId, isQuestion, questionHint),
            PreservedSurfaceText: source.OriginalSurface,
            SignName: signName);
    }

    private static bool TryMatchThirdPersonDirectionalClause(
        RichToken[] tokens,
        int startIndex,
        SignLocale targetLocale,
        LibrasLexicon? lexicon,
        bool isQuestion,
        string questionHint,
        out List<GlossSequenceItem>? clauseItems,
        out int consumed)
    {
        clauseItems = null;
        consumed = 0;

        if (ResolveAnimateParticipant(tokens[startIndex], "AGENT", lexicon) is not { } agent)
        {
            return false;
        }

        int cursor = startIndex + 1;
        while (cursor < tokens.Length && StopWords.Contains(tokens[cursor].AsciiUpper))
        {
            cursor++;
        }

        if (cursor >= tokens.Length || !TryGetDirectionalVerb(tokens[cursor].AsciiUpper, out string? verbConceptId))
        {
            return false;
        }

        cursor++;
        int afterVerb = cursor;
        while (cursor < tokens.Length && StopWords.Contains(tokens[cursor].AsciiUpper))
        {
            cursor++;
        }

        if (cursor >= tokens.Length || ResolveAnimateParticipant(tokens[cursor], "PATIENT", lexicon) is not { } patient)
        {
            return false;
        }

        // Canonical locus order: smaller ordinal token sits on left locus (LEFT_TO_RIGHT),
        // swapped argument order reverses spatial direction (RIGHT_TO_LEFT).
        string directionalVector = string.CompareOrdinal(agent.Gloss, patient.Gloss) <= 0
            ? DirectionalVerbCodes.LeftToRight
            : DirectionalVerbCodes.RightToLeft;

        clauseItems = [agent, CreateConceptItem(verbConceptId!, targetLocale, directionalVector, isQuestion, questionHint)];
        if (lexicon is not null)
        {
            clauseItems.AddRange(tokens[afterVerb..cursor]
                .Where(static t => PossessiveTokens.Contains(t.AsciiUpper))
                .Select(t => CreateSignItem(lexicon.FindWord(t.OriginalSurface, t.AsciiUpper)!, t, null, targetLocale, false, questionHint)));
        }

        clauseItems.Add(patient);
        consumed = cursor - startIndex + 1;
        return true;
    }

    private static GlossSequenceItem? ResolveAnimateParticipant(RichToken token, string semanticRole, LibrasLexicon? lexicon)
    {
        if (AnimateRoleTerms.TryGetValue(token.AsciiUpper, out string? roleLabel))
        {
            return new GlossSequenceItem(
                ConceptId: SingleWordToConcept.GetValueOrDefault(token.AsciiUpper, "NOUN_FAMILY"),
                Gloss: roleLabel,
                IsFingerspelling: false,
                FingerspellingWord: null,
                FacialExpressionHint: "NEUTRAL",
                PreservedSurfaceText: token.OriginalSurface,
                SemanticRole: semanticRole,
                SignName: lexicon?.FindWord(token.OriginalSurface, token.AsciiUpper));
        }

        if ((!token.IsSentenceStart && token.IsCapitalized)
            || PlaceNames.Contains(token.AsciiUpper)
            || PeopleNames.Contains(token.AsciiUpper))
        {
            return new GlossSequenceItem(
                ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                Gloss: token.AsciiUpper,
                IsFingerspelling: true,
                FingerspellingWord: token.AsciiUpper,
                FacialExpressionHint: "NEUTRAL",
                TokenKind: TokenCoverageKinds.FingerspellingName,
                PreservedSurfaceText: token.OriginalSurface,
                SemanticRole: semanticRole);
        }

        return null;
    }

    private static void ApplyNegationAndLocaleGrammar(
        List<GlossSequenceItem> items,
        SignLocale targetLocale,
        bool isWhQuestion,
        string[] rawTokens)
    {
        for (int idx = 0; idx < items.Count; idx++)
        {
            if (string.Equals(items[idx].ConceptId, "RESPONSE_NO", StringComparison.Ordinal))
            {
                for (int next = idx + 1; next < items.Count; next++)
                {
                    if (items[next].TokenKind == TokenCoverageKinds.Sign
                        && !string.Equals(items[next].ConceptId, "RESPONSE_NO", StringComparison.Ordinal))
                    {
                        items[next] = items[next] with { FacialExpressionHint = "NEGATION_HEAD_SHAKE" };
                        break;
                    }
                }
            }
        }

        if (string.Equals(targetLocale.LanguageCode, SignLocale.Asl, StringComparison.Ordinal))
        {
            // In ASL, clause negation often follows the predicate ("WANT WATER NO") rather than pre-verbal PT order.
            int negIdx = items.FindIndex(static x => x.ConceptId == "RESPONSE_NO");
            if (negIdx >= 0 && negIdx < items.Count - 1)
            {
                GlossSequenceItem negItem = items[negIdx];
                items.RemoveAt(negIdx);
                items.Add(negItem);
            }

            if (isWhQuestion && rawTokens.Any(WhQuestionTokens.Contains))
            {
                for (int idx = 0; idx < items.Count; idx++)
                {
                    if (items[idx].TokenKind == TokenCoverageKinds.Sign)
                    {
                        items[idx] = items[idx] with { FacialExpressionHint = "ASL_WH_FURROWED_BROWS" };
                    }
                }
            }
        }
    }

    private static bool TryMatchDirectionalClause(
        string[] tokens,
        int index,
        SignLocale targetLocale,
        bool isQuestion,
        string questionHint,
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
                item = CreateConceptItem(verbA!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion, questionHint);
                consumed = 3;
                return true;
            }

            if (SecondPersonSubjectTokens.Contains(tokens[index]) && FirstPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbA!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion, questionHint);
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
                item = CreateConceptItem(verbB!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion, questionHint);
                consumed = 3;
                return true;
            }

            if (SecondPersonSubjectTokens.Contains(tokens[index])
                && (FirstPersonObjectTokens.Contains(tokens[index + 2]) || FirstPersonSubjectTokens.Contains(tokens[index + 2])))
            {
                item = CreateConceptItem(verbB!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion, questionHint);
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
                item = CreateConceptItem(verbC!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion, questionHint);
                consumed = 2;
                return true;
            }

            if (string.Equals(tokens[index], "ME", StringComparison.Ordinal))
            {
                item = CreateConceptItem(verbC!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion, questionHint);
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
                item = CreateConceptItem(verbD!, targetLocale, DirectionalVerbCodes.FirstToSecond, isQuestion, questionHint);
                consumed = 2;
                return true;
            }

            if (FirstPersonObjectTokens.Contains(tokens[index + 1]))
            {
                item = CreateConceptItem(verbD!, targetLocale, DirectionalVerbCodes.SecondToFirst, isQuestion, questionHint);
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
        bool isQuestion,
        string questionHint = "QUESTION_RAISED_BROWS")
    {
        return new GlossSequenceItem(
            ConceptId: conceptId,
            Gloss: ResolveTargetGloss(conceptId, targetLocale),
            IsFingerspelling: false,
            FingerspellingWord: null,
            DirectionalVector: directionalVector,
            FacialExpressionHint: InferFacialHint(conceptId, isQuestion, questionHint));
    }

    private static RichToken[] TokenizeRich(string text)
    {
        List<RichToken> tokens = [];
        StringBuilder surface = new();
        bool startsSentence = true;

        void FlushCurrent()
        {
            if (surface.Length == 0)
            {
                return;
            }

            string raw = surface.ToString().Trim(':');
            surface.Clear();
            if (raw.Length == 0)
            {
                return;
            }

            string decomposed = raw.Normalize(NormalizationForm.FormD);
            StringBuilder ascii = new(decomposed.Length);
            bool hasDigits = false;
            foreach (char ch in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                if (char.IsDigit(ch))
                {
                    hasDigits = true;
                    ascii.Append(ch);
                    continue;
                }

                char upper = char.ToUpperInvariant(ch);
                if (upper is >= 'A' and <= 'Z')
                {
                    ascii.Append(upper);
                }
            }

            if (ascii.Length == 0)
            {
                return;
            }

            bool isCapitalized = char.IsLetter(raw[0]) && char.IsUpper(raw[0]);
            tokens.Add(new RichToken(
                OriginalSurface: raw,
                AsciiUpper: ascii.ToString(),
                IsCapitalized: isCapitalized,
                IsSentenceStart: startsSentence,
                HasDigits: hasDigits));
            startsSentence = false;
        }

        for (int idx = 0; idx < text.Length; idx++)
        {
            char ch = text[idx];
            if (char.IsLetterOrDigit(ch))
            {
                surface.Append(ch);
            }
            else if (ch == ':'
                     && idx > 0
                     && idx + 1 < text.Length
                     && char.IsDigit(text[idx - 1])
                     && char.IsDigit(text[idx + 1]))
            {
                surface.Append(ch);
            }
            else
            {
                FlushCurrent();
                startsSentence |= ch is '.' or '!' or '?' or '\n';
            }
        }

        FlushCurrent();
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

    private static FrozenDictionary<string, string> BuildTrigramMap()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HOW ARE YOU"] = "GREETING_HELLO",
            ["NICE MEET YOU"] = "GREETING_HELLO",
            ["FALTA DE AR"] = "URGENCY_EMERGENCY",
            ["NAO ESTOU BEM"] = "ADJ_BAD",
            ["PASSANDO MAL AQUI"] = "ADJ_BAD",
        }.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, string> BuildBigramMap()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["POR FAVOR"] = "COURTESY_PLEASE",
            ["POR GENTILEZA"] = "COURTESY_PLEASE",
            ["THANK YOU"] = "COURTESY_THANK_YOU",
            ["MUITO OBRIGADO"] = "COURTESY_THANK_YOU",
            ["MUITO OBRIGADA"] = "COURTESY_THANK_YOU",
            ["DESCULPA AI"] = "COURTESY_SORRY",
            ["EXCUSE ME"] = "COURTESY_SORRY",
            ["BOM DIA"] = "GREETING_HELLO",
            ["BOA TARDE"] = "GREETING_HELLO",
            ["BOA NOITE"] = "GREETING_HELLO",
            ["TUDO BEM"] = "GREETING_HELLO",
            ["COMO VAI"] = "GREETING_HELLO",
            ["GOOD MORNING"] = "GREETING_HELLO",
            ["GOOD AFTERNOON"] = "GREETING_HELLO",
            ["GOOD EVENING"] = "GREETING_HELLO",
            ["GOOD NIGHT"] = "GREETING_HELLO",
            ["PASSANDO MAL"] = "ADJ_BAD",
        }.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, string> BuildSingleWordMap()
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal)
        {
            // 2.1 Saudações e Cortesia
            ["OLA"] = "GREETING_HELLO",
            ["OI"] = "GREETING_HELLO",
            ["OPA"] = "GREETING_HELLO",
            ["EI"] = "GREETING_HELLO",
            ["HELLO"] = "GREETING_HELLO",
            ["HI"] = "GREETING_HELLO",
            ["HEY"] = "GREETING_HELLO",
            ["OBRIGADO"] = "COURTESY_THANK_YOU",
            ["OBRIGADA"] = "COURTESY_THANK_YOU",
            ["GRATO"] = "COURTESY_THANK_YOU",
            ["GRATA"] = "COURTESY_THANK_YOU",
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
            ["CLARO"] = "RESPONSE_YES",
            ["YES"] = "RESPONSE_YES",
            ["NAO"] = "RESPONSE_NO",
            ["NUNCA"] = "RESPONSE_NO",
            ["NO"] = "RESPONSE_NO",
            ["NOT"] = "RESPONSE_NO",

            // 2.2 Pronomes e Núcleo Frasal
            ["EU"] = "PRONOUN_I",
            ["I"] = "PRONOUN_I",
            ["MIM"] = "PRONOUN_I",
            ["VOCE"] = "PRONOUN_YOU",
            ["VOCES"] = "PRONOUN_YOU",
            ["TU"] = "PRONOUN_YOU",
            ["YOU"] = "PRONOUN_YOU",
            ["QUERO"] = "VERB_WANT",
            ["QUER"] = "VERB_WANT",
            ["QUERER"] = "VERB_WANT",
            ["QUEREMOS"] = "VERB_WANT",
            ["QUEREM"] = "VERB_WANT",
            ["QUERIA"] = "VERB_WANT",
            ["GOSTARIA"] = "VERB_WANT",
            ["WANT"] = "VERB_WANT",
            ["WANTS"] = "VERB_WANT",
            ["AGUA"] = "NOUN_WATER",
            ["SEDE"] = "NOUN_WATER",
            ["BEBER"] = "NOUN_WATER",
            ["TOMAR"] = "NOUN_WATER",
            ["WATER"] = "NOUN_WATER",
            ["THIRSTY"] = "NOUN_WATER",
            ["DRINK"] = "NOUN_WATER",
            ["PRECISO"] = "VERB_NEED",
            ["PRECISA"] = "VERB_NEED",
            ["PRECISAR"] = "VERB_NEED",
            ["PRECISAMOS"] = "VERB_NEED",
            ["PRECISAVA"] = "VERB_NEED",
            ["NECESSITO"] = "VERB_NEED",
            ["NEED"] = "VERB_NEED",
            ["NEEDS"] = "VERB_NEED",
            ["ENTENDO"] = "VERB_UNDERSTAND",
            ["ENTENDE"] = "VERB_UNDERSTAND",
            ["ENTENDER"] = "VERB_UNDERSTAND",
            ["ENTENDI"] = "VERB_UNDERSTAND",
            ["COMPREENDO"] = "VERB_UNDERSTAND",
            ["COMPREENDI"] = "VERB_UNDERSTAND",
            ["UNDERSTAND"] = "VERB_UNDERSTAND",
            ["UNDERSTOOD"] = "VERB_UNDERSTAND",
            ["ESPERO"] = "VERB_WAIT",
            ["ESPERA"] = "VERB_WAIT",
            ["ESPERE"] = "VERB_WAIT",
            ["ESPERAR"] = "VERB_WAIT",
            ["AGUARDE"] = "VERB_WAIT",
            ["AGUARDAR"] = "VERB_WAIT",
            ["CALMA"] = "VERB_WAIT",
            ["WAIT"] = "VERB_WAIT",
            ["WAITING"] = "VERB_WAIT",

            // 2.3 Verbos Direcionais
            ["AJUDO"] = "VERB_HELP",
            ["AJUDA"] = "VERB_HELP",
            ["AJUDE"] = "VERB_HELP",
            ["AJUDAR"] = "VERB_HELP",
            ["AJUDANDO"] = "VERB_HELP",
            ["AUXILIO"] = "VERB_HELP",
            ["HELP"] = "VERB_HELP",
            ["HELPS"] = "VERB_HELP",
            ["HELPING"] = "VERB_HELP",
            ["DOU"] = "VERB_GIVE",
            ["DAR"] = "VERB_GIVE",
            ["ENTREGO"] = "VERB_GIVE",
            ["ENTREGA"] = "VERB_GIVE",
            ["ENTREGAR"] = "VERB_GIVE",
            ["GIVE"] = "VERB_GIVE",
            ["GIVES"] = "VERB_GIVE",
            ["PERGUNTO"] = "VERB_ASK",
            ["PERGUNTA"] = "VERB_ASK",
            ["PERGUNTAR"] = "VERB_ASK",
            ["PERGUNTE"] = "VERB_ASK",
            ["DUVIDA"] = "VERB_ASK",
            ["ASK"] = "VERB_ASK",
            ["ASKS"] = "VERB_ASK",
            ["QUESTION"] = "VERB_ASK",
            ["AVISO"] = "VERB_TELL",
            ["AVISA"] = "VERB_TELL",
            ["AVISAR"] = "VERB_TELL",
            ["DIGO"] = "VERB_TELL",
            ["DIZ"] = "VERB_TELL",
            ["DIZER"] = "VERB_TELL",
            ["FALO"] = "VERB_TELL",
            ["FALAR"] = "VERB_TELL",
            ["CONVERSAR"] = "VERB_TELL",
            ["CONTAR"] = "VERB_TELL",
            ["TELL"] = "VERB_TELL",
            ["TELLS"] = "VERB_TELL",
            ["SPEAK"] = "VERB_TELL",
            ["SAY"] = "VERB_TELL",
            ["TALK"] = "VERB_TELL",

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
            ["ENXAQUECA"] = "NOUN_HEAD",
            ["TONTURA"] = "NOUN_HEAD",
            ["HEAD"] = "NOUN_HEAD",
            ["HEADACHE"] = "NOUN_HEAD",
            ["TORAX"] = "NOUN_CHEST",
            ["PEITO"] = "NOUN_CHEST",
            ["CORACAO"] = "NOUN_CHEST",
            ["RESPIRAR"] = "NOUN_CHEST",
            ["CHEST"] = "NOUN_CHEST",
            ["HEART"] = "NOUN_CHEST",
            ["ABDOMEN"] = "NOUN_STOMACH",
            ["BARRIGA"] = "NOUN_STOMACH",
            ["ESTOMAGO"] = "NOUN_STOMACH",
            ["NAUSEA"] = "NOUN_STOMACH",
            ["ENJOO"] = "NOUN_STOMACH",
            ["STOMACH"] = "NOUN_STOMACH",
            ["BELLY"] = "NOUN_STOMACH",
            ["MEDICO"] = "NOUN_DOCTOR",
            ["MEDICA"] = "NOUN_DOCTOR",
            ["DOUTOR"] = "NOUN_DOCTOR",
            ["DOUTORA"] = "NOUN_DOCTOR",
            ["ENFERMEIRO"] = "NOUN_DOCTOR",
            ["ENFERMEIRA"] = "NOUN_DOCTOR",
            ["DOCTOR"] = "NOUN_DOCTOR",
            ["NURSE"] = "NOUN_DOCTOR",
            ["HOSPITAL"] = "NOUN_HOSPITAL",
            ["CLINICA"] = "NOUN_HOSPITAL",
            ["UPA"] = "NOUN_HOSPITAL",
            ["POSTO"] = "NOUN_HOSPITAL",
            ["REMEDIO"] = "NOUN_MEDICINE",
            ["REMEDIOS"] = "NOUN_MEDICINE",
            ["MEDICAMENTO"] = "NOUN_MEDICINE",
            ["COMPRIMIDO"] = "NOUN_MEDICINE",
            ["RECEITA"] = "NOUN_MEDICINE",
            ["MEDICINE"] = "NOUN_MEDICINE",
            ["PILL"] = "NOUN_MEDICINE",
            ["EMERGENCIA"] = "URGENCY_EMERGENCY",
            ["URGENCIA"] = "URGENCY_EMERGENCY",
            ["URGENTE"] = "URGENCY_EMERGENCY",
            ["SOCORRO"] = "URGENCY_EMERGENCY",
            ["GRAVE"] = "URGENCY_EMERGENCY",
            ["SOS"] = "URGENCY_EMERGENCY",
            ["EMERGENCY"] = "URGENCY_EMERGENCY",
            ["MELHOR"] = "STATUS_BETTER",
            ["MELHOREI"] = "STATUS_BETTER",
            ["BEM"] = "STATUS_BETTER",
            ["OTIMO"] = "STATUS_BETTER",
            ["BETTER"] = "STATUS_BETTER",
            ["GOOD"] = "STATUS_BETTER",
            ["FINE"] = "STATUS_BETTER",
            ["PIOR"] = "STATUS_WORSE",
            ["PIOREI"] = "STATUS_WORSE",
            ["PIOROU"] = "STATUS_WORSE",
            ["WORSE"] = "STATUS_WORSE",

            // 2.5 Interseção MINDS-Libras
            ["BANHEIRO"] = "NOUN_BATHROOM",
            ["SANITARIO"] = "NOUN_BATHROOM",
            ["TOALETE"] = "NOUN_BATHROOM",
            ["BATHROOM"] = "NOUN_BATHROOM",
            ["RESTROOM"] = "NOUN_BATHROOM",
            ["TOILET"] = "NOUN_BATHROOM",
            ["MEDO"] = "NOUN_FEAR",
            ["PAVOR"] = "NOUN_FEAR",
            ["ASSUSTADO"] = "NOUN_FEAR",
            ["ASSUSTADA"] = "NOUN_FEAR",
            ["NERVOSO"] = "NOUN_FEAR",
            ["NERVOSA"] = "NOUN_FEAR",
            ["FEAR"] = "NOUN_FEAR",
            ["AFRAID"] = "NOUN_FEAR",
            ["SCARED"] = "NOUN_FEAR",
            ["RUIM"] = "ADJ_BAD",
            ["MAL"] = "ADJ_BAD",
            ["DOENTE"] = "ADJ_BAD",
            ["PESSIMO"] = "ADJ_BAD",
            ["BAD"] = "ADJ_BAD",
            ["SICK"] = "ADJ_BAD",
            ["ILL"] = "ADJ_BAD",
            ["VACINA"] = "NOUN_VACCINE",
            ["VACINAS"] = "NOUN_VACCINE",
            ["INJECAO"] = "NOUN_VACCINE",
            ["VACCINE"] = "NOUN_VACCINE",
            ["VONTADE"] = "NOUN_WILL",
            ["DESEJO"] = "NOUN_WILL",
            ["WILL"] = "NOUN_WILL",
            ["DESIRE"] = "NOUN_WILL",
            ["ALUNO"] = "NOUN_STUDENT",
            ["ALUNA"] = "NOUN_STUDENT",
            ["ESTUDANTE"] = "NOUN_STUDENT",
            ["ESTUDAR"] = "NOUN_STUDENT",
            ["ESCOLA"] = "NOUN_STUDENT",
            ["AULA"] = "NOUN_STUDENT",
            ["STUDENT"] = "NOUN_STUDENT",
            ["SCHOOL"] = "NOUN_STUDENT",
            ["STUDY"] = "NOUN_STUDENT",
            ["CONHECO"] = "VERB_KNOW",
            ["CONHECE"] = "VERB_KNOW",
            ["CONHECER"] = "VERB_KNOW",
            ["SEI"] = "VERB_KNOW",
            ["SABER"] = "VERB_KNOW",
            ["KNOW"] = "VERB_KNOW",
            ["KNOWS"] = "VERB_KNOW",
            ["MACA"] = "NOUN_APPLE",
            ["COMER"] = "NOUN_APPLE",
            ["COMIDA"] = "NOUN_APPLE",
            ["FOME"] = "NOUN_APPLE",
            ["APPLE"] = "NOUN_APPLE",
            ["FOOD"] = "NOUN_APPLE",
            ["EAT"] = "NOUN_APPLE",
            ["CINCO"] = "NUM_FIVE",
            ["FIVE"] = "NUM_FIVE",
            ["BARULHO"] = "NOUN_NOISE",
            ["SOM"] = "NOUN_NOISE",
            ["NOISE"] = "NOUN_NOISE",

            // 2.6 Conceitos Cotidianos / Regionalismos
            ["CASA"] = "NOUN_HOME",
            ["LAR"] = "NOUN_HOME",
            ["MORAR"] = "NOUN_HOME",
            ["HOME"] = "NOUN_HOME",
            ["HOUSE"] = "NOUN_HOME",
            ["FAMILIA"] = "NOUN_FAMILY",
            ["MAE"] = "NOUN_FAMILY",
            ["PAI"] = "NOUN_FAMILY",
            ["FILHO"] = "NOUN_FAMILY",
            ["FILHA"] = "NOUN_FAMILY",
            ["IRMA"] = "NOUN_FAMILY",
            ["IRMAO"] = "NOUN_FAMILY",
            ["SISTER"] = "NOUN_FAMILY",
            ["BROTHER"] = "NOUN_FAMILY",
            ["FAMILY"] = "NOUN_FAMILY",
            ["PARENTS"] = "NOUN_FAMILY",
            ["TRABALHO"] = "NOUN_WORK",
            ["TRABALHAR"] = "NOUN_WORK",
            ["EMPREGO"] = "NOUN_WORK",
            ["SERVICO"] = "NOUN_WORK",
            ["WORK"] = "NOUN_WORK",
            ["JOB"] = "NOUN_WORK",
        };

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

