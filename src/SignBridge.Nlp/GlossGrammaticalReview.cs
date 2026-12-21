using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Conservative handling of explicitly supplied grammatical cues. Camera facial
/// coefficients are NOT linguistic labels. This is a bounded rule/abstention
/// policy, not an expression recognizer or a general grammar of Libras/ASL.
/// </summary>
internal static class GlossGrammaticalReview
{
    private static string Concept(GlossTokenInput t) => (t.ConceptId ?? "").Trim().ToUpperInvariant();
    private static string Hint(GlossTokenInput t) => (t.FacialExpressionHint ?? "").Trim().ToUpperInvariant();
    private static bool Negation(GlossTokenInput t) => Hint(t) is "NEGATION" or "NEGATION_HEAD_SHAKE";
    private static bool Question(GlossTokenInput t) => Hint(t).Contains("QUESTION", StringComparison.Ordinal);

    internal static bool NeedsControlledPath(GlossToSentenceRequest request) =>
        request.Tokens.Any(t => Negation(t) || Question(t) || Concept(t) == "RESPONSE_NO");

    internal static (GlossToSentenceRequest Request, string? ReviewReason) Prepare(GlossToSentenceRequest request)
    {
        IReadOnlyList<GlossTokenInput> tokens = request.Tokens;
        bool hasNegationHint = tokens.Any(Negation);
        bool hasQuestionHint = tokens.Any(Question);
        int noCount = tokens.Count(t => Concept(t) == "RESPONSE_NO");

        // WH facial movement indicates a possible class of question, not its
        // missing interrogative word (where, who, when, etc.). No WH realization
        // is validated in the current concept inventory, so never invent one.
        if (tokens.Any(t => Hint(t) == "WH_QUESTION"))
        {
            return (request, "WH_QUESTION_NEEDS_LEXICAL_REVIEW");
        }

        // A negative question may be valid; this bounded synthesizer cannot
        // determine its scope. Likewise, simultaneous yes/no may be multiple
        // conversational turns. Preserve the raw glosses for manual review.
        if ((hasQuestionHint && (hasNegationHint || noCount > 0)) ||
            ((hasNegationHint || noCount > 0) && tokens.Any(t => Concept(t) == "RESPONSE_YES")) ||
            noCount > 1)
        {
            return (request, "COMBINED_GRAMMATICAL_CUES_REVIEW");
        }

        if (hasQuestionHint)
        {
            if (tokens.Any(t => Question(t) &&
                (!t.FacialExpressionConfirmed ||
                 Hint(t) is not ("QUESTION_RAISED_BROWS" or "YES_NO_QUESTION"))))
            {
                return (request, "UNCONFIRMED_QUESTION_CUE");
            }
        }

        if (noCount == 1)
        {
            // A standalone explicit NO can be translated as NO. A prefix
            // NO with a supported single clause has clear bounded scope.
            if (tokens.Count == 1)
            {
                return (request, null);
            }
            int noIndex = Array.FindIndex(tokens.ToArray(), t => Concept(t) == "RESPONSE_NO");
            var clause = tokens.Where(t => Concept(t) != "RESPONSE_NO").ToArray();
            if (noIndex == 0 && CanNegateSingleClause(clause))
            {
                return (request, null);
            }
            // A trailing NO is only interpreted as clause negation if the
            // observed clause carries explicitly confirmed matching evidence.
            if (noIndex == tokens.Count - 1 && ConfirmedPredicateNegation(clause) && CanNegateSingleClause(clause))
            {
                return (WithPrefixNo(request, clause), null);
            }
            return (request, "NEGATION_SCOPE_NEEDS_REVIEW");
        }

        if (hasNegationHint)
        {
            // Frowning or lowered eyebrows are insufficient. An explicit
            // reviewer-confirmed negation on the predicate of a bounded
            // single clause is required if there is no lexical NÃO/NO.
            if (!ConfirmedPredicateNegation(tokens))
            {
                return (request, "UNCONFIRMED_NEGATION_CUE");
            }
            if (!CanNegateSingleClause(tokens))
            {
                return (request, "NEGATION_SCOPE_NEEDS_REVIEW");
            }
            return (WithPrefixNo(request, tokens), null);
        }

        return (request, null);
    }

    private static bool ConfirmedPredicateNegation(IReadOnlyList<GlossTokenInput> clause) =>
        clause.Count > 0 && Negation(clause[0]) && clause[0].FacialExpressionConfirmed;

    // Restrict automatic clause negation to exactly the existing, known
    // nonclinical predicate realizations; do not assign polarity over a long
    // sequence or guess a directional actor.
    private static bool CanNegateSingleClause(IReadOnlyList<GlossTokenInput> clause)
    {
        if (clause.Count is < 1 or > 2 || clause.Any(t =>
            !string.Equals((t.DirectionalVector ?? DirectionalVerbCodes.None).Trim(),
                DirectionalVerbCodes.None, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        string predicate = Concept(clause[0]);
        if (clause.Count == 1)
        {
            return predicate is "VERB_WANT" or "NOUN_WILL" or "VERB_NEED" or "VERB_UNDERSTAND" or "VERB_KNOW";
        }
        string obj = Concept(clause[1]);
        return (predicate == "VERB_WANT" && obj is ("NOUN_WATER" or "NOUN_APPLE" or "NOUN_HOME")) ||
               (predicate == "VERB_NEED" && obj is ("NOUN_WATER" or "VERB_HELP"));
    }

    private static GlossToSentenceRequest WithPrefixNo(GlossToSentenceRequest request, IReadOnlyList<GlossTokenInput> clause) =>
        request with { Tokens = [new GlossTokenInput("RESPONSE_NO", "NÃO"), .. clause] };

    internal static GlossToSentenceResult Review(GlossToSentenceRequest request, string reason) =>
        new("", RuleBasedGlossToSentenceSynthesizer.NormalizeTargetLanguage(request.TargetLanguage),
            SignLocale.Parse(request.SourceSignLocale).Code, GlossToSentenceEngine.ReviewRequired,
            UsedFallback: false, CacheHit: false, RequiresReview: true, ReviewReason: reason);
}
