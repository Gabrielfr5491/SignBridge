namespace SignBridge.Core.Pivot;

/// <summary>
/// Deterministic seed catalog matching the closed 40-concept MVP vocabulary from Spike D.
/// All unverified glosses, regional variants and manual alphabet entries enter explicitly marked
/// <see cref="LinguisticValidationStatus.PendingValidation"/>, and <see cref="FalseCognates"/> stays empty (Rule #4).
/// </summary>
public static class MvpSemanticSeedCatalog
{
    public static DateTimeOffset SeedTimestampUtc { get; } = new(2026, 11, 19, 0, 0, 0, TimeSpan.Zero);

    private const string DefaultPendingReference =
        "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda";

    private const string MindsReference =
        "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana";

    private const string AslPendingReference =
        "Rótulo provisório para alinhamento ASL Citizen / revisão surda";

    private const string RegionalCandidateReference =
        "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo";

    private const string FingerspellingPendingReference =
        "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda";

    private sealed record MvpSeedSpec(
        string ConceptId,
        string PtBr,
        string EnUs,
        string Category,
        bool IsDirectionalVerb,
        string ProvisionalLibrasGloss,
        string ProvisionalAslGloss,
        string LibrasSourceReference,
        bool IncludeRegionalCandidates);

    private static readonly MvpSeedSpec[] Specs =
    [
        // 2.1 Saudações e Cortesia (6)
        new("GREETING_HELLO", "Olá / Oi", "Hello / Hi", "Greeting", false, "OLA", "HELLO", DefaultPendingReference, false),
        new("COURTESY_THANK_YOU", "Obrigado(a)", "Thank you", "Courtesy", false, "OBRIGADO", "THANK_YOU", DefaultPendingReference, false),
        new("COURTESY_PLEASE", "Por favor", "Please", "Courtesy", false, "POR_FAVOR", "PLEASE", DefaultPendingReference, false),
        new("COURTESY_SORRY", "Desculpa", "Sorry", "Courtesy", false, "DESCULPA", "SORRY", DefaultPendingReference, false),
        new("RESPONSE_YES", "Sim", "Yes", "Courtesy", false, "SIM", "YES", DefaultPendingReference, false),
        new("RESPONSE_NO", "Não", "No", "Courtesy", false, "NAO", "NO", DefaultPendingReference, false),

        // 2.2 Pronomes e Núcleo Frasal / Roteiro da Banca (7)
        new("PRONOUN_I", "Eu", "I / Me", "CorePhrase", false, "EU", "ME", DefaultPendingReference, false),
        new("PRONOUN_YOU", "Você", "You", "CorePhrase", false, "VOCE", "YOU", DefaultPendingReference, false),
        new("VERB_WANT", "Querer", "Want", "CorePhrase", false, "QUERER", "WANT", DefaultPendingReference, false),
        new("NOUN_WATER", "Água", "Water", "CorePhrase", false, "AGUA", "WATER", DefaultPendingReference, false),
        new("VERB_NEED", "Precisar", "Need", "CorePhrase", false, "PRECISAR", "NEED", DefaultPendingReference, false),
        new("VERB_UNDERSTAND", "Entender", "Understand", "CorePhrase", false, "ENTENDER", "UNDERSTAND", DefaultPendingReference, false),
        new("VERB_WAIT", "Esperar", "Wait", "CorePhrase", false, "ESPERAR", "WAIT", DefaultPendingReference, false),

        // 2.3 Verbos Direcionais (4)
        new("VERB_HELP", "Ajudar", "Help", "DirectionalVerb", true, "AJUDAR", "HELP", DefaultPendingReference, false),
        new("VERB_GIVE", "Dar", "Give", "DirectionalVerb", true, "DAR", "GIVE", DefaultPendingReference, false),
        new("VERB_ASK", "Perguntar", "Ask", "DirectionalVerb", true, "PERGUNTAR", "ASK", DefaultPendingReference, false),
        new("VERB_TELL", "Avisar / Dizer", "Tell", "DirectionalVerb", true, "AVISAR", "TELL", DefaultPendingReference, false),

        // 2.4 Apoio à Triagem Médica (10)
        new("SYMPTOM_PAIN", "Dor", "Pain", "MedicalTriage", false, "DOR", "PAIN", DefaultPendingReference, false),
        new("NOUN_HEAD", "Cabeça", "Head", "MedicalTriage", false, "CABECA", "HEAD", DefaultPendingReference, false),
        new("NOUN_CHEST", "Tórax / Peito", "Chest", "MedicalTriage", false, "TORAX", "CHEST", DefaultPendingReference, false),
        new("NOUN_STOMACH", "Abdômen / Barriga", "Stomach", "MedicalTriage", false, "ABDOMEN", "STOMACH", DefaultPendingReference, false),
        new("NOUN_DOCTOR", "Médico(a)", "Doctor", "MedicalTriage", false, "MEDICO", "DOCTOR", DefaultPendingReference, false),
        new("NOUN_HOSPITAL", "Hospital", "Hospital", "MedicalTriage", false, "HOSPITAL", "HOSPITAL", DefaultPendingReference, false),
        new("NOUN_MEDICINE", "Remédio", "Medicine", "MedicalTriage", false, "REMEDIO", "MEDICINE", DefaultPendingReference, false),
        new("URGENCY_EMERGENCY", "Emergência", "Emergency", "MedicalTriage", false, "EMERGENCIA", "EMERGENCY", DefaultPendingReference, false),
        new("STATUS_BETTER", "Melhor", "Better", "MedicalTriage", false, "MELHOR", "BETTER", DefaultPendingReference, false),
        new("STATUS_WORSE", "Pior", "Worse", "MedicalTriage", false, "PIOR", "WORSE", DefaultPendingReference, false),

        // 2.5 Interseção Direta com MINDS-Libras (10)
        new("NOUN_BATHROOM", "Banheiro", "Bathroom", "MindsLibras", false, "BANHEIRO", "BATHROOM", MindsReference, false),
        new("NOUN_FEAR", "Medo", "Fear", "MindsLibras", false, "MEDO", "FEAR", MindsReference, false),
        new("ADJ_BAD", "Ruim", "Bad", "MindsLibras", false, "RUIM", "BAD", MindsReference, false),
        new("NOUN_VACCINE", "Vacina", "Vaccine", "MindsLibras", false, "VACINA", "VACCINE", MindsReference, false),
        new("NOUN_WILL", "Vontade", "Will / Desire", "MindsLibras", false, "VONTADE", "WILL", MindsReference, false),
        new("NOUN_STUDENT", "Aluno", "Student", "MindsLibras", false, "ALUNO", "STUDENT", MindsReference, false),
        new("VERB_KNOW", "Conhecer", "Know", "MindsLibras", false, "CONHECER", "KNOW", MindsReference, false),
        new("NOUN_APPLE", "Maçã", "Apple", "MindsLibras", false, "MACA", "APPLE", MindsReference, false),
        new("NUM_FIVE", "Cinco", "Five", "MindsLibras", false, "CINCO", "FIVE", MindsReference, false),
        new("NOUN_NOISE", "Barulho", "Noise", "MindsLibras", false, "BARULHO", "NOISE", MindsReference, false),

        // 2.6 Conceitos Cotidianos / Candidatos a Regionalismos (3)
        new("NOUN_HOME", "Casa", "Home", "EverydayRegional", false, "CASA", "HOME", DefaultPendingReference, true),
        new("NOUN_FAMILY", "Família", "Family", "EverydayRegional", false, "FAMILIA", "FAMILY", DefaultPendingReference, true),
        new("NOUN_WORK", "Trabalho", "Work", "EverydayRegional", false, "TRABALHO", "WORK", DefaultPendingReference, true),
    ];

    public static IReadOnlyList<ConceptNode> Concepts { get; } = BuildConcepts();

    public static IReadOnlyList<SignVariant> SignVariants { get; } = BuildVariants();

    public static IReadOnlyList<FingerspellingMap> FingerspellingMaps { get; } = BuildFingerspellingMaps();

    public static IReadOnlyList<FalseCognateEntry> FalseCognates { get; } = [];

    private static ConceptNode[] BuildConcepts()
    {
        ConceptNode[] result = new ConceptNode[Specs.Length];
        for (int i = 0; i < Specs.Length; i++)
        {
            MvpSeedSpec s = Specs[i];
            result[i] = new ConceptNode
            {
                ConceptId = s.ConceptId,
                SemanticLabelPtBr = s.PtBr,
                SemanticLabelEnUs = s.EnUs,
                Category = s.Category,
                IsDirectionalVerb = s.IsDirectionalVerb,
                CreatedAtUtc = SeedTimestampUtc,
            };
        }

        return result;
    }

    private static SignVariant[] BuildVariants()
    {
        List<SignVariant> list = new(86);
        long id = 1;

        foreach (MvpSeedSpec spec in Specs)
        {
            list.Add(new SignVariant
            {
                Id = id++,
                ConceptId = spec.ConceptId,
                LanguageCode = SignLocale.Libras,
                RegionCode = SignLocale.RegionBrazil,
                Gloss = spec.ProvisionalLibrasGloss,
                AnimationClipUrl = null,
                SourceReference = spec.LibrasSourceReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        foreach (MvpSeedSpec spec in Specs)
        {
            list.Add(new SignVariant
            {
                Id = id++,
                ConceptId = spec.ConceptId,
                LanguageCode = SignLocale.Asl,
                RegionCode = SignLocale.RegionUnitedStates,
                Gloss = spec.ProvisionalAslGloss,
                AnimationClipUrl = null,
                SourceReference = AslPendingReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        foreach (MvpSeedSpec spec in Specs.Where(static s => s.IncludeRegionalCandidates))
        {
            list.Add(new SignVariant
            {
                Id = id++,
                ConceptId = spec.ConceptId,
                LanguageCode = SignLocale.Libras,
                RegionCode = SignLocale.RegionBahia,
                Gloss = spec.ProvisionalLibrasGloss,
                AnimationClipUrl = null,
                SourceReference = RegionalCandidateReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        foreach (MvpSeedSpec spec in Specs.Where(static s => s.IncludeRegionalCandidates))
        {
            list.Add(new SignVariant
            {
                Id = id++,
                ConceptId = spec.ConceptId,
                LanguageCode = SignLocale.Libras,
                RegionCode = SignLocale.RegionSaoPaulo,
                Gloss = spec.ProvisionalLibrasGloss,
                AnimationClipUrl = null,
                SourceReference = RegionalCandidateReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        return [.. list];
    }

    private static FingerspellingMap[] BuildFingerspellingMaps()
    {
        List<FingerspellingMap> list = new(52);
        long id = 1;

        for (char c = 'A'; c <= 'Z'; c++)
        {
            string letter = c.ToString();
            char lower = char.ToLowerInvariant(c);
            list.Add(new FingerspellingMap
            {
                Id = id++,
                SourceLanguage = SignLocale.Libras,
                TargetLanguage = SignLocale.Asl,
                Letter = letter,
                TargetPoseKey = $"asl_letter_{lower}",
                AnimationClipUrl = null,
                SourceReference = FingerspellingPendingReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        for (char c = 'A'; c <= 'Z'; c++)
        {
            string letter = c.ToString();
            char lower = char.ToLowerInvariant(c);
            list.Add(new FingerspellingMap
            {
                Id = id++,
                SourceLanguage = SignLocale.Asl,
                TargetLanguage = SignLocale.Libras,
                Letter = letter,
                TargetPoseKey = $"libras_letter_{lower}",
                AnimationClipUrl = null,
                SourceReference = FingerspellingPendingReference,
                ValidationStatus = LinguisticValidationStatus.PendingValidation,
                UpdatedAtUtc = SeedTimestampUtc,
            });
        }

        return [.. list];
    }
}
