using System.Collections.Frozen;

namespace SignBridge.Nlp;

public enum PortugueseTense
{
    Present,
    Past,
    Future,
}

/// <summary>Who does the action. "Você" and "a gente" are conjugated like "ele".</summary>
public enum PortuguesePerson
{
    I = 0,
    HeOrYou = 1,
    We = 2,
    They = 3,
}

/// <summary>
/// Conjugates the infinitive that names a Libras sign. Signs have no tense or person, so only the forms a short
/// everyday message needs are covered.
/// </summary>
public static class PortugueseVerb
{
    /// <summary>Names that end like a verb but are not one.</summary>
    private static readonly FrozenSet<string> NotVerbs = new[]
    {
        "abajur", "acendedor", "administrador", "açúcar", "amador", "amor", "anterior", "apesar", "apresentador",
        "arredor", "aspirador", "ator", "autor", "azar", "banner", "bar", "calor", "cantor", "caráter", "castor",
        "celular", "center", "classificador", "colaborador", "colher", "computador", "consultor", "consumidor",
        "coordenador", "cor", "criador", "câncer", "defensor", "devagar", "diretor", "dor", "doutor", "dólar",
        "editor", "eleitor", "elevador", "embaixador", "equador", "escolar", "escritor", "exterior", "familiar",
        "fator", "favor", "flor", "fundador", "governador", "hacker", "horror", "humor", "imperador", "inferior",
        "instrutor", "inter", "interior", "investidor", "jogador", "júpiter", "lar", "leitor", "libertador",
        "liquidificador", "lugar", "líder", "madagáscar", "maior", "major", "mar", "melhor", "milhar", "militar", "mister",
        "monitor", "morador", "motor", "mulher", "niger", "nuclear", "oscar", "par", "parlamentar", "particular",
        "pastor", "per", "pintor", "pior", "placar", "popular", "por", "prazer", "procurador", "produtor",
        "professor", "projetor", "promotor", "qualquer", "rapper", "redor", "regular", "reitor", "repórter",
        "revólver", "rumor", "sabor", "salvador", "seguidor", "senador", "senhor", "sequer", "servidor", "setor",
        "similar", "sir", "solar", "super", "superior", "terror", "titular", "torcedor", "trabalhador", "treinador",
        "tutor", "twitter", "uber", "valor", "vencedor", "ventilador", "vereador", "vestibular", "vigor", "zíper",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Present (eu, você, nós, vocês) and past of the verbs no rule covers.</summary>
    private static readonly FrozenDictionary<string, string[]> Irregular = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["ser"] = ["sou", "é", "somos", "são", "fui", "foi", "fomos", "foram"],
        ["estar"] = ["estou", "está", "estamos", "estão", "estive", "esteve", "estivemos", "estiveram"],
        ["ter"] = ["tenho", "tem", "temos", "têm", "tive", "teve", "tivemos", "tiveram"],
        ["ir"] = ["vou", "vai", "vamos", "vão", "fui", "foi", "fomos", "foram"],
        ["vir"] = ["venho", "vem", "vimos", "vêm", "vim", "veio", "viemos", "vieram"],
        ["ver"] = ["vejo", "vê", "vemos", "veem", "vi", "viu", "vimos", "viram"],
        ["prever"] = ["prevejo", "prevê", "prevemos", "preveem", "previ", "previu", "previmos", "previram"],
        ["dar"] = ["dou", "dá", "damos", "dão", "dei", "deu", "demos", "deram"],
        ["fazer"] = ["faço", "faz", "fazemos", "fazem", "fiz", "fez", "fizemos", "fizeram"],
        ["satisfazer"] = ["satisfaço", "satisfaz", "satisfazemos", "satisfazem", "satisfiz", "satisfez", "satisfizemos", "satisfizeram"],
        ["dizer"] = ["digo", "diz", "dizemos", "dizem", "disse", "disse", "dissemos", "disseram"],
        ["trazer"] = ["trago", "traz", "trazemos", "trazem", "trouxe", "trouxe", "trouxemos", "trouxeram"],
        ["saber"] = ["sei", "sabe", "sabemos", "sabem", "soube", "soube", "soubemos", "souberam"],
        ["caber"] = ["caibo", "cabe", "cabemos", "cabem", "coube", "coube", "coubemos", "couberam"],
        ["poder"] = ["posso", "pode", "podemos", "podem", "pude", "pôde", "pudemos", "puderam"],
        ["querer"] = ["quero", "quer", "queremos", "querem", "quis", "quis", "quisemos", "quiseram"],
        ["perder"] = ["perco", "perde", "perdemos", "perdem", "perdi", "perdeu", "perdemos", "perderam"],
        ["valer"] = ["valho", "vale", "valemos", "valem", "vali", "valeu", "valemos", "valeram"],
        ["ler"] = ["leio", "lê", "lemos", "leem", "li", "leu", "lemos", "leram"],
        ["crer"] = ["creio", "crê", "cremos", "creem", "cri", "creu", "cremos", "creram"],
        ["requer"] = ["requeiro", "requer", "requeremos", "requerem", "requeri", "requereu", "requeremos", "requereram"],
        ["rir"] = ["rio", "ri", "rimos", "riem", "ri", "riu", "rimos", "riram"],
        ["sorrir"] = ["sorrio", "sorri", "sorrimos", "sorriem", "sorri", "sorriu", "sorrimos", "sorriram"],
        ["pedir"] = ["peço", "pede", "pedimos", "pedem", "pedi", "pediu", "pedimos", "pediram"],
        ["impedir"] = ["impeço", "impede", "impedimos", "impedem", "impedi", "impediu", "impedimos", "impediram"],
        ["medir"] = ["meço", "mede", "medimos", "medem", "medi", "mediu", "medimos", "mediram"],
        ["ouvir"] = ["ouço", "ouve", "ouvimos", "ouvem", "ouvi", "ouviu", "ouvimos", "ouviram"],
        ["dormir"] = ["durmo", "dorme", "dormimos", "dormem", "dormi", "dormiu", "dormimos", "dormiram"],
        ["subir"] = ["subo", "sobe", "subimos", "sobem", "subi", "subiu", "subimos", "subiram"],
        ["sumir"] = ["sumo", "some", "sumimos", "somem", "sumi", "sumiu", "sumimos", "sumiram"],
        ["fugir"] = ["fujo", "foge", "fugimos", "fogem", "fugi", "fugiu", "fugimos", "fugiram"],
        ["cuspir"] = ["cuspo", "cospe", "cuspimos", "cospem", "cuspi", "cuspiu", "cuspimos", "cuspiram"],
        ["cobrir"] = ["cubro", "cobre", "cobrimos", "cobrem", "cobri", "cobriu", "cobrimos", "cobriram"],
        ["descobrir"] = ["descubro", "descobre", "descobrimos", "descobrem", "descobri", "descobriu", "descobrimos", "descobriram"],
        ["tossir"] = ["tusso", "tosse", "tossimos", "tossem", "tossi", "tossiu", "tossimos", "tossiram"],
        ["proibir"] = ["proíbo", "proíbe", "proibimos", "proíbem", "proibi", "proibiu", "proibimos", "proibiram"],
        ["reunir"] = ["reúno", "reúne", "reunimos", "reúnem", "reuni", "reuniu", "reunimos", "reuniram"],
        ["construir"] = ["construo", "constrói", "construímos", "constroem", "construí", "construiu", "construímos", "construíram"],
        ["destruir"] = ["destruo", "destrói", "destruímos", "destroem", "destruí", "destruiu", "destruímos", "destruíram"],
        ["odiar"] = ["odeio", "odeia", "odiamos", "odeiam", "odiei", "odiou", "odiamos", "odiaram"],
        ["doer"] = ["doo", "dói", "doemos", "doem", "doí", "doeu", "doemos", "doeram"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The last "e" of these verbs becomes "i" when I do it: sentir, eu sinto.</summary>
    private static readonly FrozenSet<string> SwitchesToI = new[]
    {
        "sentir", "mentir", "servir", "vestir", "seguir", "conseguir", "repetir", "preferir", "sugerir", "inserir",
        "transferir", "referir", "divertir", "competir", "refletir", "investir", "despir", "aderir",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>These keep the "i" for everyone: agredir, ele agride.</summary>
    private static readonly FrozenSet<string> AlwaysI = new[] { "agredir", "prevenir", "regredir", "progredir" }
        .ToFrozenSet(StringComparer.Ordinal);

    public static bool IsInfinitive(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.Length > 1
            && char.IsLower(word[0]) // "Uber" is a name
            && (word.EndsWith("ar", StringComparison.Ordinal) || word.EndsWith("er", StringComparison.Ordinal)
                || word.EndsWith("ir", StringComparison.Ordinal) || word is "pôr" or "propor" or "expor")
            && !word.Contains(' ', StringComparison.Ordinal)
            && !NotVerbs.Contains(word);
    }

    /// <param name="infinitive">In lower case, one for which <see cref="IsInfinitive"/> is true.</param>
    public static string Conjugate(string infinitive, PortuguesePerson person, PortugueseTense tense)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(infinitive);
        if (tense == PortugueseTense.Future)
        {
            string going = Irregular["ir"][(int)person];
            return infinitive == "ir" ? going : $"{going} {infinitive}";
        }

        int form = (int)person + (tense == PortugueseTense.Past ? 4 : 0);
        if (Irregular.TryGetValue(infinitive, out string[]? forms))
        {
            return forms[form];
        }

        // Compounds follow the verb they come from: manter and obter like ter, propor like pôr.
        if (infinitive is "manter" or "obter" or "conter" or "deter")
        {
            string own = Irregular["ter"][form];
            return infinitive[..^3] + (own is "tem" ? "tém" : own);
        }

        if (infinitive is "pôr" or "propor" or "expor")
        {
            string[] put = ["ponho", "põe", "pomos", "põem", "pus", "pôs", "pusemos", "puseram"];
            return infinitive[..^3] + put[form];
        }

        string stem = infinitive[..^2];
        return infinitive[^2..] switch
        {
            "ar" => EndingInAr(stem, form),
            "er" => EndingInEr(stem, form),
            _ => EndingInIr(infinitive, stem, form),
        };
    }

    private static string EndingInAr(string stem, int form)
    {
        if (stem.EndsWith('e') && form is 0 or 1 or 3)
        {
            stem += "i"; // passear, eu passeio
        }

        if (form == 4)
        {
            return stem[^1] switch
            {
                'c' => stem[..^1] + "quei",
                'g' => stem + "uei",
                'ç' => stem[..^1] + "cei",
                _ => stem + "ei",
            };
        }

        string[] endings = ["o", "a", "amos", "am", "ei", "ou", "amos", "aram"];
        return stem + endings[form];
    }

    private static string EndingInEr(string stem, int form)
    {
        if (form == 0)
        {
            return KeepSoundBeforeO(stem) + "o";
        }

        string[] endings = ["o", "e", "emos", "em", "i", "eu", "emos", "eram"];
        return stem + endings[form];
    }

    private static string EndingInIr(string infinitive, string stem, int form)
    {
        if (stem.EndsWith('a'))
        {
            string[] fall = ["io", "i", "ímos", "em", "í", "iu", "ímos", "íram"]; // cair, eu caio
            return stem + fall[form];
        }

        if (stem.EndsWith('u') && !stem.EndsWith("gu", StringComparison.Ordinal))
        {
            string[] conclude = ["o", "i", "ímos", "em", "í", "iu", "ímos", "íram"]; // concluir, ele conclui
            return stem + conclude[form];
        }

        if (stem.EndsWith("uz", StringComparison.Ordinal) && form == 1)
        {
            return stem; // traduzir, ele traduz
        }

        int lastE = stem.LastIndexOf('e');
        if (lastE >= 0
            && ((SwitchesToI.Contains(infinitive) && form == 0) || (AlwaysI.Contains(infinitive) && form is 0 or 1 or 3)))
        {
            stem = $"{stem[..lastE]}i{stem[(lastE + 1)..]}";
        }

        if (form == 0)
        {
            return KeepSoundBeforeO(stem) + "o";
        }

        string[] endings = ["o", "e", "imos", "em", "i", "iu", "imos", "iram"];
        return stem + endings[form];
    }

    /// <summary>Conhecer, conheço; dirigir, dirijo; seguir, sigo.</summary>
    private static string KeepSoundBeforeO(string stem)
    {
        if (stem.EndsWith("gu", StringComparison.Ordinal))
        {
            return stem[..^1];
        }

        return stem[^1] switch
        {
            'c' => stem[..^1] + "ç",
            'g' => stem[..^1] + "j",
            _ => stem,
        };
    }
}
