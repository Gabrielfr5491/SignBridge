namespace SignBridge.Nlp;

/// <summary>
/// The face that goes with the signs of a Libras sentence. Questions with "qual", "onde" or "quem" furrow the forehead, and the
/// ones answered with yes or no raise the eyebrows ("Língua Brasileira de Sinais II", UFSC).
/// </summary>
internal static class LibrasFace
{
    public const string RaisedBrows = "QUESTION_RAISED_BROWS";
    public const string FurrowedBrows = "QUESTION_FURROWED_BROWS";
    public const string HeadShake = "NEGATION_HEAD_SHAKE";
    public const string Neutral = "NEUTRAL";

    /// <summary>The face of the question, or a neutral one, and the first word that has it.</summary>
    public static (string Hint, int From) OfQuestion(IReadOnlyList<string> tokens)
    {
        IReadOnlyList<int> asked = LibrasMusts.QuestionAt(tokens);
        bool hasMark = tokens[^1] == "?";
        if (asked.Count == 0 || !(hasMark || LibrasMusts.AsksWithoutMark(tokens, asked)))
        {
            return (hasMark ? RaisedBrows : Neutral, 0);
        }

        // In "bom dia, qual é o seu nome?" the greeting is not part of the question.
        int from = asked[0] - 1;
        while (from > 0 && tokens[from - 1] is not ("," or ":"))
        {
            from--;
        }

        return (FurrowedBrows, from);
    }

    /// <summary>The face of a message of one or more sentences, when it is the same for all of its signs.</summary>
    public static string OfMessage(string message)
    {
        string[] faces = [.. PortugueseSentences.Split(message).Select(static tokens => OfQuestion(tokens).Hint)];
        return faces.Contains(FurrowedBrows) ? FurrowedBrows : faces.Contains(RaisedBrows) ? RaisedBrows : Neutral;
    }
}
