using System.Collections.Frozen;

namespace SignBridge.Nlp;

public enum PortugueseTense
{
    Present,
    Past,
    Future,

    /// <summary>What somebody wants another person to do: "quero que você ajude".</summary>
    Wished,

    /// <summary>How it was for a while: "ontem eu estava doente".</summary>
    PastState,

    /// <summary>What may happen: "se você quiser", "quando eu chegar".</summary>
    Supposed,

    /// <summary>What is good or difficult to do: "é melhor vocês esperarem".</summary>
    Judged,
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
        "abajur", "acendedor", "açúcar", "administrador", "altar", "amador", "amor", "angular", "anterior", "apesar",
        "apresentador", "ar", "arredor", "aspirador", "ator", "autor", "avatar", "azar", "banner", "bar", "bem-estar",
        "bilhar", "browser", "cadáver", "calcanhar", "calor", "câncer", "cantor", "capilar", "caráter",
        "cardiovascular", "castor", "caviar", "celular", "center", "chanceler", "char", "classificador", "colaborador",
        "colher", "computador", "consular", "consultor", "consumidor", "container", "coordenador", "cor", "cover",
        "criador", "curricular", "czar", "defensor", "designer", "devagar", "diretor", "dólar", "dor", "doutor",
        "driver", "editor", "eleitor", "elementar", "elevador", "embaixador", "encoder", "equador", "escolar",
        "escritor", "espetacular", "estelar", "éter", "exterior", "familiar", "fator", "favor", "flor", "freezer",
        "fundador", "governador", "hacker", "hambúrguer", "hiper", "horror", "humor", "ímpar", "imperador", "inferior",
        "instrutor", "inter", "interdisciplinar", "interior", "investidor", "irregular", "jaguar", "jogador", "júpiter",
        "lar", "laser", "lazer", "leitor", "libertador", "líder", "liminar", "linear", "liquidificador", "lugar",
        "madagáscar", "maior", "major", "mar", "mártir", "melhor", "milhar", "militar", "mister", "molecular",
        "monitor", "morador", "motor", "mulher", "multidisciplinar", "muscular", "néctar", "niger", "noir", "nuclear",
        "oscar", "paladar", "par", "parlamentar", "particular", "pastor", "patamar", "per", "perpendicular", "pilar",
        "pintor", "pior", "placar", "player", "polar", "popular", "pôquer", "por", "pôster", "prazer", "preliminar",
        "proconsular", "procurador", "produtor", "professor", "projetor", "promotor", "qualquer", "radar", "rapper",
        "redor", "regular", "reitor", "repórter", "retangular", "revólver", "rumor", "sabor", "salvador", "scanner",
        "secular", "seguidor", "senador", "senhor", "sequer", "servidor", "setor", "similar", "singular", "sir",
        "solar", "suéter", "super", "superior", "terror", "titular", "torcedor", "trabalhador", "treinador", "tutelar",
        "tutor", "twitter", "uber", "unicelular", "valor", "vapor", "vencedor", "ventilador", "vereador", "vestibular",
        "vigor", "vulgar", "zíper",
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
        ["prover"] = ["provejo", "provê", "provemos", "proveem", "provi", "proveu", "provemos", "proveram"],
        ["dar"] = ["dou", "dá", "damos", "dão", "dei", "deu", "demos", "deram"],
        ["fazer"] = ["faço", "faz", "fazemos", "fazem", "fiz", "fez", "fizemos", "fizeram"],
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
        ["requerer"] = ["requeiro", "requer", "requeremos", "requerem", "requeri", "requereu", "requeremos", "requereram"],
        ["rir"] = ["rio", "ri", "rimos", "riem", "ri", "riu", "rimos", "riram"],
        ["pedir"] = ["peço", "pede", "pedimos", "pedem", "pedi", "pediu", "pedimos", "pediram"],
        ["medir"] = ["meço", "mede", "medimos", "medem", "medi", "mediu", "medimos", "mediram"],
        ["ouvir"] = ["ouço", "ouve", "ouvimos", "ouvem", "ouvi", "ouviu", "ouvimos", "ouviram"],
        ["dormir"] = ["durmo", "dorme", "dormimos", "dormem", "dormi", "dormiu", "dormimos", "dormiram"],
        ["subir"] = ["subo", "sobe", "subimos", "sobem", "subi", "subiu", "subimos", "subiram"],
        ["sumir"] = ["sumo", "some", "sumimos", "somem", "sumi", "sumiu", "sumimos", "sumiram"],
        ["fugir"] = ["fujo", "foge", "fugimos", "fogem", "fugi", "fugiu", "fugimos", "fugiram"],
        ["cuspir"] = ["cuspo", "cospe", "cuspimos", "cospem", "cuspi", "cuspiu", "cuspimos", "cuspiram"],
        ["cobrir"] = ["cubro", "cobre", "cobrimos", "cobrem", "cobri", "cobriu", "cobrimos", "cobriram"],
        ["tossir"] = ["tusso", "tosse", "tossimos", "tossem", "tossi", "tossiu", "tossimos", "tossiram"],
        ["proibir"] = ["proíbo", "proíbe", "proibimos", "proíbem", "proibi", "proibiu", "proibimos", "proibiram"],
        ["reunir"] = ["reúno", "reúne", "reunimos", "reúnem", "reuni", "reuniu", "reunimos", "reuniram"],
        ["construir"] = ["construo", "constrói", "construímos", "constroem", "construí", "construiu", "construímos", "construíram"],
        ["destruir"] = ["destruo", "destrói", "destruímos", "destroem", "destruí", "destruiu", "destruímos", "destruíram"],
        ["doer"] = ["doo", "dói", "doemos", "doem", "doí", "doeu", "doemos", "doeram"],
        ["roer"] = ["roo", "rói", "roemos", "roem", "roí", "roeu", "roemos", "roeram"],
        ["pôr"] = ["ponho", "põe", "pomos", "põem", "pus", "pôs", "pusemos", "puseram"],
        ["engolir"] = ["engulo", "engole", "engolimos", "engolem", "engoli", "engoliu", "engolimos", "engoliram"],
        ["polir"] = ["pulo", "pule", "polimos", "pulem", "poli", "poliu", "polimos", "poliram"],
        ["sacudir"] = ["sacudo", "sacode", "sacudimos", "sacodem", "sacudi", "sacudiu", "sacudimos", "sacudiram"],
        ["reaver"] = ["recupero", "recupera", "reavemos", "recuperam", "reouve", "reouve", "reouvemos", "reouveram"],
        ["consumir"] = ["consumo", "consome", "consumimos", "consomem", "consumi", "consumiu", "consumimos", "consumiram"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>All verbs with these endings are made from them: propor, refazer, equivaler, descobrir, impedir.</summary>
    private static readonly string[] Roots = ["por", "fazer", "valer", "construir", "cobrir", "pedir"];

    /// <summary>With these endings only some are: manter is made from ter, but bater is not.</summary>
    private static readonly FrozenDictionary<string, string> MadeFrom = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["abster"] = "ter",
        ["ater"] = "ter",
        ["conter"] = "ter",
        ["deter"] = "ter",
        ["entreter"] = "ter",
        ["manter"] = "ter",
        ["obter"] = "ter",
        ["reter"] = "ter",
        ["advir"] = "vir",
        ["convir"] = "vir",
        ["intervir"] = "vir",
        ["provir"] = "vir",
        ["prever"] = "ver",
        ["rever"] = "ver",
        ["sorrir"] = "rir",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>What somebody wishes, for the verbs that do not make it from "eu".</summary>
    private static readonly FrozenDictionary<string, string[]> Wishes = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["ser"] = ["seja", "seja", "sejamos", "sejam"],
        ["estar"] = ["esteja", "esteja", "estejamos", "estejam"],
        ["ir"] = ["vá", "vá", "vamos", "vão"],
        ["dar"] = ["dê", "dê", "demos", "deem"],
        ["saber"] = ["saiba", "saiba", "saibamos", "saibam"],
        ["querer"] = ["queira", "queira", "queiramos", "queiram"],
        ["haver"] = ["haja", "haja", "hajamos", "hajam"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The last "e" of these verbs becomes "i" when I do it: sentir, eu sinto.</summary>
    private static readonly FrozenSet<string> SwitchesToI = new[]
    {
        "sentir", "mentir", "servir", "vestir", "seguir", "conseguir", "repetir", "preferir", "sugerir", "inserir",
        "transferir", "referir", "divertir", "competir", "refletir", "investir", "despir", "aderir", "conferir",
        "consentir", "deferir", "desmentir", "diferir", "ferir", "indeferir", "inferir", "interferir", "proferir",
        "revestir", "digerir", "convergir", "divergir",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The vowel said the loudest is written with an accent: ajuizar, eu ajuízo.</summary>
    private static readonly FrozenDictionary<string, string> Loudest = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["aguar"] = "águ",
        ["ajuizar"] = "ajuíz",
        ["arruinar"] = "arruín",
        ["desaguar"] = "deságu",
        ["enraizar"] = "enraíz",
        ["enxaguar"] = "enxágu",
        ["saudar"] = "saúd",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>They end in -iar, but are said like passear: odiar, eu odeio.</summary>
    private static readonly FrozenSet<string> SaidLikePassear = new[]
    {
        "ansiar", "incendiar", "intermediar", "mediar", "odiar", "remediar",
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
                || word.EndsWith("ir", StringComparison.Ordinal) || word == "pôr"
                || (word.Length > 3 && word.EndsWith("por", StringComparison.Ordinal)))
            && !word.Contains(' ', StringComparison.Ordinal)
            && !NotVerbs.Contains(word);
    }

    /// <param name="infinitive">In lower case, one for which <see cref="IsInfinitive"/> is true.</param>
    public static string Conjugate(string infinitive, PortuguesePerson person, PortugueseTense tense)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(infinitive);
        switch (tense)
        {
            case PortugueseTense.Future:
                string going = Irregular["ir"][(int)person];
                return infinitive == "ir" ? going : $"{going} {infinitive}";
            case PortugueseTense.Wished:
                return Wish(infinitive, person);
            case PortugueseTense.PastState:
                return Was(infinitive, person);
            case PortugueseTense.Supposed:
                return Suppose(infinitive, person);
            case PortugueseTense.Judged:
                return Judge(infinitive, person);
        }

        int form = (int)person + (tense == PortugueseTense.Past ? 4 : 0);
        return Irregular.TryGetValue(infinitive, out string[]? forms) ? forms[form]
            : LikeTheVerbItComesFrom(infinitive, form) ?? Regular(infinitive, form);
    }

    /// <summary>What somebody is doing: "esperando".</summary>
    public static string Doing(string infinitive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(infinitive);
        return infinitive == "pôr" ? "pondo" : infinitive[..^1] + "ndo";
    }

    /// <summary>"Se eu puder" is made from "eles puderam".</summary>
    private static string Suppose(string infinitive, PortuguesePerson person)
    {
        string root = Conjugate(infinitive, PortuguesePerson.They, PortugueseTense.Past)[..^2];
        string unaccented = root.EndsWith("ír", StringComparison.Ordinal) ? root[..^2] + "ir" : root; // caírem, but cair
        return person switch
        {
            PortuguesePerson.We => unaccented + "mos",
            PortuguesePerson.They => root + "em",
            _ => unaccented,
        };
    }

    /// <summary>The infinitive also changes with who does it: "irmos", "irem".</summary>
    private static string Judge(string infinitive, PortuguesePerson person) => person switch
    {
        PortuguesePerson.We => infinitive.Replace('ô', 'o') + "mos",
        PortuguesePerson.They when infinitive.EndsWith("air", StringComparison.Ordinal) => infinitive[..^2] + "írem", // saírem
        PortuguesePerson.They => infinitive.Replace('ô', 'o') + "em",
        _ => infinitive,
    };

    /// <summary>"Eu era", "eu estava", "eu queria".</summary>
    private static string Was(string infinitive, PortuguesePerson person)
    {
        string root = MadeFrom.GetValueOrDefault(infinitive) ?? infinitive;
        (string stem, string[] endings) = root switch
        {
            "ser" => ("", ["era", "era", "éramos", "eram"]),
            "ter" => (infinitive[..^3], ["tinha", "tinha", "tínhamos", "tinham"]),
            "vir" => (infinitive[..^3], ["vinha", "vinha", "vínhamos", "vinham"]),
            "pôr" => ("", ["punha", "punha", "púnhamos", "punham"]),
            [.., 'a', 'r'] => (infinitive[..^2], ["ava", "ava", "ávamos", "avam"]),
            [.., 'a' or 'u', 'i', 'r'] when !root.EndsWith("guir", StringComparison.Ordinal) =>
                (infinitive[..^2], ["ía", "ía", "íamos", "íam"]), // cair, eu caía
            _ => (infinitive[..^2], (string[])["ia", "ia", "íamos", "iam"]),
        };
        return stem + endings[(int)person];
    }

    /// <summary>Manter is conjugated like ter, propor like pôr and refazer like fazer.</summary>
    private static string? LikeTheVerbItComesFrom(string infinitive, int form)
    {
        string? root = MadeFrom.GetValueOrDefault(infinitive)
            ?? Roots.FirstOrDefault(end => infinitive.EndsWith(end, StringComparison.Ordinal));
        if (root is null)
        {
            return null;
        }

        string own = Irregular[root == "por" ? "pôr" : root][form];
        string accented = (root, form) is ("ter" or "vir", 1) ? own.Replace('e', 'é') : own; // ele mantém, eles mantêm
        return infinitive[..^root.Length] + accented;
    }

    /// <summary>"Quero que você ajude": it is made from "eu ajudo".</summary>
    private static string Wish(string infinitive, PortuguesePerson person)
    {
        if (Wishes.TryGetValue(infinitive, out string[]? forms))
        {
            return forms[(int)person];
        }

        bool ar = infinitive.EndsWith("ar", StringComparison.Ordinal);
        string stem = Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Present)[..^1];
        if (person == PortuguesePerson.We)
        {
            stem = ar ? infinitive[..^2] : stem.Replace('ú', 'u').Replace('í', 'i'); // reúno, reunamos
        }

        if (ar)
        {
            stem = stem[^1] switch
            {
                'c' => stem[..^1] + "qu",
                'g' => stem + "u",
                'ç' => stem[..^1] + "c",
                _ => stem,
            };
        }

        string[] endings = ar ? ["e", "e", "emos", "em"] : ["a", "a", "amos", "am"];
        return stem + endings[(int)person];
    }

    private static string Regular(string infinitive, int form)
    {
        string stem = infinitive[..^2];
        return infinitive[^2..] switch
        {
            "ar" => EndingInAr(infinitive, stem, form),
            "er" => EndingInEr(stem, form),
            _ => EndingInIr(infinitive, stem, form),
        };
    }

    private static string EndingInAr(string infinitive, string stem, int form)
    {
        if (form is 0 or 1 or 3 && Loudest.TryGetValue(infinitive, out string? accented))
        {
            stem = accented;
        }
        else if (form is 0 or 1 or 3 && (stem.EndsWith('e') || SaidLikePassear.Contains(infinitive)))
        {
            stem = stem.EndsWith('e') ? stem + "i" : stem[..^1] + "ei"; // passear, eu passeio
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
