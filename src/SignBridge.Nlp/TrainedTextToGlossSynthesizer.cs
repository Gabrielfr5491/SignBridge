using System.Collections.Frozen;
using System.Text.RegularExpressions;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Portuguese → Libras with the signs and the order of Libras (<see cref="LibrasTranslator"/>), as the items that the avatar
/// plays. A word alone that <see cref="RuleBasedTextToGlossSynthesizer"/> finds in its list keeps the sign it has there.
/// </summary>
internal static partial class TrainedTextToGlossSynthesizer
{
    private const string No = "NÃO";

    // The tutor teaches the sign of each concept, so the site offers to practise the ones of the sentence.
    private static readonly FrozenDictionary<string, string> ConceptByGloss = MvpSemanticSeedCatalog.Concepts
        .ToFrozenDictionary(GlossOf, static concept => concept.ConceptId, StringComparer.Ordinal);

    // Courtesy keeps its smile inside a question: "bom dia, qual é o seu nome?"
    private static readonly FrozenSet<string> CourtesyConcepts =
        FrozenSet.ToFrozenSet(["GREETING_HELLO", "COURTESY_THANK_YOU", "COURTESY_PLEASE"], StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> People = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["1S"] = "EU",
        ["2S"] = "VOCÊ",
        ["3S"] = "ELE",
        ["1P"] = "NÓS",
        ["2P"] = "VOCÊS",
        ["3P"] = "ELES",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// Null when <paramref name="wordByWord"/> already says the only word of the message, or when no translation keeps all that
    /// it cannot lose.
    /// </summary>
    public static TextToGlossResult? Synthesize(LibrasTranslator translator, TextToGlossRequest request, TextToGlossResult wordByWord)
    {
        int words = PortugueseTokens.Split(request.Text).Count(static token => char.IsLetterOrDigit(token[0]));
        if (words == 0 || (words == 1 && wordByWord.CoverageStatus == PhraseCoverageStatuses.Covered))
        {
            return null;
        }

        Func<string, (string SignName, string Label)?> senseOf =
            RuleBasedTextToGlossSynthesizer.SensesOf(request.Text, request.DisambiguationChoice);
        if (translator.Translate(request.Text, RuleFor) is not { } sentences)
        {
            return null;
        }

        List<GlossSequenceItem> items = [.. sentences.SelectMany(sentence => ItemsOf(sentence, senseOf))];
        if (items.Count == 0)
        {
            return null;
        }

        string[] uncovered = [.. items.Where(static item => item.TokenKind == TokenCoverageKinds.UncoveredText).Select(static item => item.Gloss)];
        return new TextToGlossResult(
            NormalizedInput: RuleBasedTextToGlossSynthesizer.CollapseWhitespace(request.Text),
            SourceLanguage: "pt-BR",
            TargetSignLocale: SignLocale.Parse(request.TargetSignLocale).Code,
            Items: items,
            Engine: TextToGlossEngine.TrainedTranslation,
            UsedFallback: false,
            CacheHit: false,
            CoverageStatus: uncovered.Length == 0 ? PhraseCoverageStatuses.Covered
                : uncovered.Length < items.Count ? PhraseCoverageStatuses.Partial
                : PhraseCoverageStatuses.Uncovered,
            UntranslatedSpans: uncovered);

        FixedWord? RuleFor(IReadOnlyList<string> tokens, int at) =>
            senseOf(tokens[at]) is { } sense ? new FixedWord(sense.SignName)
            : RuleBasedTextToGlossSynthesizer.IsSpelledName(tokens[at], isSentenceStart: at == 0) ? new FixedWord(null)
            : null;
    }

    private static IEnumerable<GlossSequenceItem> ItemsOf(
        LibrasTranslation sentence, Func<string, (string SignName, string Label)?> senseOf)
    {
        IReadOnlyList<string> tokens = sentence.Tokens;
        (string face, int from) = LibrasFace.OfQuestion(tokens);
        bool afterNo = false;
        foreach (TranslatedSign sign in sentence.Signs)
        {
            string hint = afterNo ? LibrasFace.HeadShake : sign.Token < 0 || sign.Token >= from ? face : LibrasFace.Neutral;
            if (sign.SignName is { } name)
            {
                afterNo = name == No;
                string words = sign.Token < 0 ? string.Empty : string.Join(' ', tokens.Skip(sign.Token).Take(sign.Words));
                yield return SignItem(name, words, sign.Denies && hint == LibrasFace.Neutral ? LibrasFace.HeadShake : hint) is var item
                    && sign.Token >= 0 && senseOf(tokens[sign.Token]) is { } sense
                        ? item with { Gloss = sense.Label }
                        : item;
                continue;
            }

            afterNo = false;
            string token = tokens[sign.Token];
            if (LibrasSignChoices.IsNumber(token))
            {
                foreach (char digit in char.IsAsciiDigit(token[0]) ? token : "1")
                {
                    yield return SignItem(digit.ToString(), token, hint);
                }
            }
            else
            {
                yield return RuleBasedTextToGlossSynthesizer.CreateWordItem(token, isSentenceStart: sign.Token == 0, hint);
            }
        }
    }

    private static GlossSequenceItem SignItem(string name, string words, string hint)
    {
        string gloss = GlossOf(name);
        string? concept = ConceptByGloss.GetValueOrDefault(gloss);
        string letters = char.IsAsciiDigit(name[0]) && name.Length == 1 ? name : RuleBasedTextToGlossSynthesizer.NormalizeToAsciiLettersUpper(name);
        return new GlossSequenceItem(
            ConceptId: concept ?? $"SIGN_{letters}",
            Gloss: gloss,
            IsFingerspelling: false,
            FingerspellingWord: null,
            FacialExpressionHint: concept is not null && (hint == LibrasFace.Neutral || CourtesyConcepts.Contains(concept))
                ? RuleBasedTextToGlossSynthesizer.InferFacialHint(concept, isQuestion: false)
                : hint,
            PreservedSurfaceText: words.Length == 0 ? null : words,
            SignName: name);
    }

    /// <summary>What people read: "NÃO TER", "MARCAR", "EU AJUDAR VOCÊ", "MUITO BOM".</summary>
    internal static string GlossOf(string signName)
    {
        string name = signName.Split('&')[0];
        if (Directed().Match(name) is { Success: true } directed)
        {
            name = $"{People[directed.Groups[1].Value]} {directed.Groups[2].Value} {People[directed.Groups[3].Value]}";
        }

        name = name.EndsWith("(+)", StringComparison.Ordinal) ? $"MUITO {name[..^3]}"
            : name.EndsWith("(-)", StringComparison.Ordinal) ? $"POUCO {name[..^3]}"
            : name;
        return name.Replace('_', ' ');
    }

    /// <summary>The sign that the avatar has for a concept, as in <c>"concepts"</c> of <c>models/avatar-signs/signs.json</c>.</summary>
    private static string GlossOf(ConceptNode concept) => concept.ConceptId switch
    {
        "NOUN_CHEST" => "PEITO",
        "NOUN_STOMACH" => "BARRIGA",
        "NOUN_WORK" => "TRABALHAR",
        "NUM_FIVE" => "5",
        _ => concept.SemanticLabelPtBr.Split(" / ")[0].Replace("(a)", string.Empty, StringComparison.Ordinal).ToUpperInvariant(),
    };

    [GeneratedRegex("^([123][SP])_(.+)_([123][SP])$")]
    private static partial Regex Directed();
}
