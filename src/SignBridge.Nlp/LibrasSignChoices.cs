using System.Collections.Frozen;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace SignBridge.Nlp;

/// <summary>A sign that a word can stand for, and what is known about the pair, from 0 to 255.</summary>
/// <param name="Verb">
/// The same number for the signs of one verb, among the ones of that word: AVISAR, NÃO_AVISAR and 1S_AVISAR_2S. -1 for the
/// signs of an expression.
/// </param>
/// <param name="Apart">
/// Of an expression, the words that people also sign by themselves, as bits: in "suco de laranja" the sign is LARANJA&amp;FRUTA,
/// and SUCO is signed too.
/// </param>
internal sealed record SignChoice(LibrasSignName Sign, byte[] Features, int Verb, int Apart = 0);

/// <summary>What the rules need to know about a sign, whatever the name it is shown with.</summary>
[Flags]
internal enum SignTraits : byte
{
    None = 0,

    /// <summary>Says "no" by itself: NÃO_PODER, SEM, NADA.</summary>
    Denies = 1,

    /// <summary>A verb with the "no" inside: NÃO_PODER.</summary>
    IsNegativeForm = 2,
    IsNo = 4,

    /// <summary>NOME.</summary>
    IsName = 8,

    /// <summary>SE, QUANDO and ATÉ.</summary>
    Joins = 16,

    /// <summary>"Posso emprestar a caneta" asks for it, and also offers it.</summary>
    GoesBothWays = 32,

    /// <summary>NÃO_TER.</summary>
    IsLack = 64,
}

/// <param name="Movement">Two names with the same movement look the same.</param>
/// <param name="Id">How the network numbers the movement.</param>
/// <param name="Use">How much people use it, from 0 to 255.</param>
/// <param name="From">Who the sign starts at: the speaker in 1S_AJUDAR_2S. Unknown for the signs that go nowhere.</param>
/// <param name="To">Who it ends at.</param>
internal sealed record LibrasSignName(int Movement, int Id, byte Use, SignTraits Traits, Person From, Person To, string Text)
{
    public bool Denies => Has(SignTraits.Denies);

    public bool Has(SignTraits trait) => (Traits & trait) != 0;
}

/// <summary>What a word of the sentence can become: some signs and, in <paramref name="Itself"/>, the word as it is.</summary>
/// <param name="Itself">
/// Place of the word itself after the signs, or -1 when it cannot be shown as it is: punctuation, "não", and a word whose sign
/// depends on the words around.
/// </param>
internal sealed record WordChoices(IReadOnlyList<SignChoice> Signs, int Itself)
{
    /// <summary>The same word with only the signs that <paramref name="keeps"/> accepts.</summary>
    public WordChoices With(Func<SignChoice, bool> keeps)
    {
        SignChoice[] kept = [.. Signs.Where(keeps)];
        return new WordChoices(kept, Itself < 0 ? -1 : kept.Length);
    }
}

/// <summary>
/// The signs that each Portuguese word or expression can stand for, computed by
/// <c>tools/libras_translation/export_translation.py</c>. Words are found by a hash of 64 bits, so their text is not kept.
/// </summary>
internal sealed class LibrasSignChoices
{
    /// <summary>12 signs and the word itself.</summary>
    public const int Slots = 13;

    public const int Features = 14;
    public const int FormFeature = 0;
    public const int LemmaFeature = 2;
    public const int SameNameFeature = 4;
    public const int SameLemmaFeature = 5;
    public const int ExpressionFeature = 11;

    /// <summary>What a feature says when people used the sign for that word at least one time in ten.</summary>
    public const int ClearUse = 170;

    private const int SeenFeature = 1;
    private const int UseFeature = 10;
    private const int LengthFeature = 12;
    private const int ItselfFeature = 13;
    private const int LongestExpression = 6;
    private const int SupportedFormat = 3;
    private const int ChoiceSize = 3 + Features;
    private const int ExpressionSize = 4;
    private const int SenseSize = 3;
    private const byte NoVerb = byte.MaxValue;
    private const string AnyNumber = "#";
    private const string FirstPerson = "eu "; // before "jogo", for the signs of the verb, without the ones of the noun
    private const int DroppableBit = 1 << 15;

    private readonly LibrasSignName[] _names;
    private readonly SignChoice[] _withoutWord;
    private readonly Table _words;
    private readonly Table _expressions;
    private readonly Table _plainExpressions; // names of the dictionary with several words, without accents
    private readonly Table _senses; // the words around that choose the sign of a word: "febre baixar"
    private readonly FrozenDictionary<string, Accented> _accents;

    private LibrasSignChoices(BinaryReader reader)
    {
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("SBLT"u8) || reader.ReadInt32() != SupportedFormat
            || reader.ReadInt32() != Slots || reader.ReadInt32() != Features || reader.ReadInt32() != LongestExpression)
        {
            throw new InvalidDataException("The list of signs for each word has another format.");
        }

        _names = new LibrasSignName[reader.ReadInt32()];
        for (int i = 0; i < _names.Length; i++)
        {
            _names[i] = ReadName(reader);
        }

        int withoutWord = reader.ReadInt32();
        _withoutWord = ReadChoices(reader.ReadBytes(withoutWord * ChoiceSize));
        _words = new Table(reader, ChoiceSize, withIds: true);
        _expressions = new Table(reader, ExpressionSize, withIds: false);
        _plainExpressions = new Table(reader, ExpressionSize, withIds: false);
        _senses = new Table(reader, SenseSize, withIds: false);
        Dictionary<string, Accented> accents = new(StringComparer.Ordinal);
        for (int left = reader.ReadInt32(); left > 0; left--)
        {
            bool sure = reader.ReadBoolean();
            string word = ReadText(reader);
            accents[PortugueseTokens.Fold(word)] = new Accented(word, sure);
        }

        _accents = accents.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public static LibrasSignChoices Load(string path)
    {
        using GZipStream file = new(File.OpenRead(path), CompressionMode.Decompress);
        using BinaryReader reader = new(new BufferedStream(file, 1 << 16), Encoding.UTF8);
        return new LibrasSignChoices(reader);
    }

    /// <summary>How the network numbers a word; 0 is a word it does not know.</summary>
    public int IdOf(string token) => (_words.Find(Normal(token))?.Id ?? 0) & ~DroppableBit;

    /// <summary>Whether people often leave the word out, as they do with "de" and "está".</summary>
    public bool IsDroppable(string token) => ((_words.Find(Normal(token))?.Id ?? 0) & DroppableBit) != 0;

    /// <summary>
    /// Puts back the accents people leave out on a phone. "Voce" is always "você"; "esta" becomes "está" only when another
    /// word shows that the writer does not use accents. A capital letter in the middle of the sentence is a name, and stays
    /// as it was written. Same rule as <c>tools/libras_translation/accents.py</c>.
    /// </summary>
    public IReadOnlyList<string> RestoreAccents(IReadOnlyList<string> tokens)
    {
        Accented?[] known =
        [
            .. tokens.Select((token, i) => IsName(tokens, i) ? null : _accents.GetValueOrDefault(token.ToLowerInvariant())),
        ];
        if (!known.Any(static word => word is { Sure: true }))
        {
            return tokens;
        }

        bool never = tokens.All(static token => token.All(char.IsAscii));
        return
        [
            .. tokens.Select((token, i) => known[i] is { } word && (word.Sure || never) ? InTheCaseOf(token, word.Word) : token),
        ];
    }

    /// <summary>
    /// What each place of the sentence can become. The first place is no word, and then comes each token. Same rules as
    /// <c>tools/libras_translation/candidates.py</c>.
    /// </summary>
    /// <param name="isFixed">Whether something else already chose how to say the word at that place.</param>
    public WordChoices[] For(IReadOnlyList<string> tokens, Func<int, bool> isFixed)
    {
        string[] written = [.. tokens.Select(static token => token.ToLowerInvariant())];
        string[] words = [.. tokens.Select(Normal)];
        string[] plain = [.. words.Select(PortugueseTokens.Fold)];
        WordChoices[] places = new WordChoices[tokens.Count + 1];
        places[0] = new WordChoices(IsCommand(written) ? [.. _withoutWord.Where(static choice => choice.Sign.Text != "EU")] : _withoutWord, -1);
        for (int start = 0; start < tokens.Count; start++)
        {
            List<SignChoice> signs = SignsAt(written, start);
            for (int size = 1; size <= Math.Min(LongestExpression, tokens.Count - start); size++)
            {
                AddExpression(signs, _expressions.Find(string.Join(' ', words, start, size)), size);
                AddExpression(signs, _plainExpressions.Find(string.Join(' ', plain, start, size)), size);
            }

            if (signs.Count >= Slots)
            {
                signs.RemoveRange(Slots - 1, signs.Count - Slots + 1);
            }

            bool isShown = char.IsLetterOrDigit(tokens[start][0]) && written[start] != "não";
            places[start + 1] = new WordChoices(signs, isShown ? signs.Count : -1);
        }

        foreach ((int at, int size, LibrasSignName sign) in SensesOf(words))
        {
            if (Enumerable.Range(at, size).Any(isFixed))
            {
                continue;
            }

            List<SignChoice> signs =
                [.. places[at + 1].Signs.Where(choice => choice.Sign.Movement == sign.Movement || SaysMore(choice, size))];
            PutFirst(signs, sign, byte.MaxValue, size, apart: 0);
            Array.Fill(places, new WordChoices([], -1), at + 1, size);
            places[at + 1] = new WordChoices(signs, -1);
        }

        return places;
    }

    /// <summary>How many words the sign stands for, from its own word on.</summary>
    public static int WordsOf(SignChoice sign) =>
        Math.Max(1, (int)Math.Round((double)sign.Features[LengthFeature] / byte.MaxValue * LongestExpression));

    /// <summary>What the network reads about the word itself.</summary>
    public static byte[] ItselfFeatures(string token)
    {
        byte[] features = new byte[Features];
        features[ItselfFeature] = byte.MaxValue;
        features[SeenFeature] = IsNumber(token) ? byte.MaxValue : (byte)0;
        return features;
    }

    /// <summary>"Um" and "uma" can be the number 1.</summary>
    public static bool IsNumber(string token) =>
        char.IsAsciiDigit(token[0]) || token.Equals("um", StringComparison.OrdinalIgnoreCase)
        || token.Equals("uma", StringComparison.OrdinalIgnoreCase);

    /// <summary>The token as the network and the lists know it: every number is the same one.</summary>
    public static string Normal(string token) => char.IsAsciiDigit(token[0]) ? AnyNumber : token.ToLowerInvariant();

    /// <summary>Whether people use the sign for that word, or the dictionary has it with that name.</summary>
    public static bool IsOfWord(SignChoice choice) =>
        choice.Features[FormFeature] >= ClearUse || choice.Features[LemmaFeature] >= ClearUse
        || choice.Features[SameNameFeature] >= ClearUse || choice.Features[SameLemmaFeature] >= ClearUse;

    /// <summary>Whether it is an expression of more words, and not one of the usual signs of the word itself.</summary>
    private static bool SaysMore(SignChoice choice, int size) => WordsOf(choice) > size && !IsOfWord(choice);

    /// <summary>
    /// The signs of a word, without the ones that the sentence rules out: "eu acordo" has no ACORDO, and "me avise" no
    /// 1S_AVISAR_2S, because it can be AVISAR or 2S_AVISAR_1S.
    /// </summary>
    private List<SignChoice> SignsAt(string[] words, int at)
    {
        Entry? word = LibrasVerbs.IsFirstPerson(words, at) ? _words.Find(FirstPerson + words[at]) : null;
        word ??= _words.Find(Normal(words[at]));
        List<SignChoice> signs = word is { } found ? [.. ReadChoices(found.Values)] : [];
        if (!signs.Exists(static choice => choice.Sign.From != Person.Unknown || choice.Sign.Has(SignTraits.IsName)))
        {
            return signs;
        }

        (Person doer, Person receiver) = LibrasVerbs.People(words, at);
        List<SignChoice> right = signs.FindAll(choice => LibrasVerbs.Agrees(choice.Sign, doer, receiver));
        return right.Count == 0
            ? signs
            : signs.FindAll(choice => right.Contains(choice)
                || (!choice.Sign.Has(SignTraits.IsName) && !right.Exists(other => other.Verb == choice.Verb)));
    }

    /// <summary>
    /// Whether the sentence starts with a verb that ends like a command: "respire" of RESPIRAR, "coma" of COMER. People leave
    /// "eu" out, and the network puts EU back, but a command is not about who speaks.
    /// </summary>
    private bool IsCommand(string[] words)
    {
        int first = Array.FindIndex(words, static word => word is not ("por" or "favor" or "," or "não" or "então" or "agora"));
        if (first < 0)
        {
            return false;
        }

        string stem = words[first][..^1];
        string[] verbs = words[first][^1] switch { 'e' => [stem + "ar"], 'a' => [stem + "er", stem + "ir"], _ => [] };
        List<SignChoice> signs = SignsAt(words, first);
        return verbs.Any(verb => _words.Find(verb) is { } known && ReadChoices(known.Values).Any(choice =>
            choice.Sign.Text.Split('&')[0].Equals(verb, StringComparison.OrdinalIgnoreCase)
            && signs.Exists(sign => sign.Sign.Movement == choice.Sign.Movement)));
    }

    /// <summary>
    /// The words whose sign depends on the words around: "a febre não baixar" and "baixar o arquivo" are two signs. The sense
    /// that needs more words around wins, and a word that is a part of another one, like "luz" in "apagar a luz", has none.
    /// </summary>
    private IEnumerable<(int At, int Size, LibrasSignName Sign)> SensesOf(string[] words)
    {
        SortedDictionary<int, (int Size, LibrasSignName Sign)> found = [];
        for (int size = 1; size <= Math.Min(LongestExpression, words.Length); size++)
        {
            for (int start = 0; start <= words.Length - size; start++)
            {
                ReadOnlyMemory<byte> senses = _senses.Find(string.Join(' ', words, start, size))?.Values ?? default;
                for (int i = 0; i < senses.Length; i += SenseSize)
                {
                    ReadOnlySpan<byte> sense = senses.Span.Slice(i, SenseSize);
                    found[start + (sense[2] >> 4)] = (sense[2] & 0xF, _names[MemoryMarshal.Read<ushort>(sense)]);
                }
            }
        }

        int end = 0;
        foreach ((int at, (int size, LibrasSignName sign)) in found)
        {
            if (at >= end)
            {
                yield return (at, size, sign);
                end = at + size;
            }
        }
    }

    private static bool IsName(IReadOnlyList<string> tokens, int at) =>
        at > 0 && char.IsLetterOrDigit(tokens[at - 1][0]) && char.IsUpper(tokens[at][0]) && !tokens[at].All(char.IsUpper);

    private static string InTheCaseOf(string token, string word) =>
        token.Length > 1 && token.All(char.IsUpper) ? word.ToUpperInvariant()
        : char.IsUpper(token[0]) ? char.ToUpperInvariant(word[0]) + word[1..]
        : word;

    private void AddExpression(List<SignChoice> signs, Entry? expression, int size)
    {
        ReadOnlySpan<byte> found = expression is { } known ? known.Values.Span : default;
        for (int at = 0; at < found.Length; at += ExpressionSize)
        {
            PutFirst(signs, _names[MemoryMarshal.Read<ushort>(found[at..])], found[at + 2], size, found[at + 3]);
        }
    }

    /// <summary>Signs of an expression come first, because together its words say more than each one alone.</summary>
    private static void PutFirst(List<SignChoice> signs, LibrasSignName sign, byte chance, int size, int apart)
    {
        byte[] features = new byte[Features];
        features[UseFeature] = sign.Use;
        int verb = -1;
        int at = signs.FindIndex(choice => choice.Sign.Movement == sign.Movement);
        if (at >= 0)
        {
            SignChoice old = signs[at];
            old.Features.CopyTo(features, 0);
            verb = old.Verb;
            apart &= WordsOf(old) == size ? old.Apart : ~0;
            signs.RemoveAt(at);
        }

        features[ExpressionFeature] = Math.Max(features[ExpressionFeature], chance);
        features[LengthFeature] = Math.Max(features[LengthFeature], (byte)Math.Round((double)size / LongestExpression * byte.MaxValue));
        signs.Insert(0, new SignChoice(sign, features, verb, apart));
    }

    private SignChoice[] ReadChoices(ReadOnlyMemory<byte> values)
    {
        SignChoice[] choices = new SignChoice[values.Length / ChoiceSize];
        for (int i = 0; i < choices.Length; i++)
        {
            ReadOnlySpan<byte> choice = values.Span.Slice(i * ChoiceSize, ChoiceSize);
            int verb = choice[2] == NoVerb ? -1 : choice[2];
            choices[i] = new SignChoice(_names[MemoryMarshal.Read<ushort>(choice)], choice[3..].ToArray(), verb);
        }

        return choices;
    }

    private static LibrasSignName ReadName(BinaryReader reader)
    {
        (int movement, int id) = (reader.ReadUInt16(), reader.ReadUInt16());
        (byte use, SignTraits traits) = (reader.ReadByte(), (SignTraits)reader.ReadByte());
        int way = reader.ReadByte(); // 12 goes from the speaker to the listener
        return new LibrasSignName(movement, id, use, traits, (Person)(way / 10), (Person)(way % 10), ReadText(reader));
    }

    private static string ReadText(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadByte()));

    private sealed record Accented(string Word, bool Sure);

    private readonly record struct Entry(int Id, ReadOnlyMemory<byte> Values);

    /// <summary>Values by the hash of their key, with the hashes in order.</summary>
    private sealed class Table
    {
        private readonly ulong[] _keys;
        private readonly int[] _ends;
        private readonly ushort[] _ids;
        private readonly byte[] _values;
        private readonly int _size;

        public Table(BinaryReader reader, int size, bool withIds)
        {
            int count = reader.ReadInt32();
            _size = size;
            _keys = MemoryMarshal.Cast<byte, ulong>(reader.ReadBytes(count * sizeof(ulong))).ToArray();
            _ends = MemoryMarshal.Cast<byte, int>(reader.ReadBytes(count * sizeof(int))).ToArray();
            _ids = withIds ? MemoryMarshal.Cast<byte, ushort>(reader.ReadBytes(count * sizeof(ushort))).ToArray() : [];
            _values = reader.ReadBytes(count == 0 ? 0 : _ends[^1] * size);
        }

        public Entry? Find(string key)
        {
            int at = Array.BinarySearch(_keys, Hash(key));
            if (at < 0)
            {
                return null;
            }

            int start = at == 0 ? 0 : _ends[at - 1];
            return new Entry(_ids.Length == 0 ? 0 : _ids[at], _values.AsMemory(start * _size, (_ends[at] - start) * _size));
        }

        /// <summary>FNV-1a of 64 bits. The export makes sure that no two keys share one.</summary>
        private static ulong Hash(string key)
        {
            ulong hash = 0xCBF29CE484222325;
            foreach (byte value in Encoding.UTF8.GetBytes(key))
            {
                hash = (hash ^ value) * 0x100000001B3;
            }

            return hash;
        }
    }
}
