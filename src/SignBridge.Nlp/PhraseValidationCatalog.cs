using System.Globalization;
using System.Text;

namespace SignBridge.Nlp;

/// <summary>
/// Metadata describing a low-risk sentence in SignBridge's 24-phrase validation and demonstration catalog.
/// </summary>
public sealed record PhraseCatalogEntry(
    string Id,
    string Category,
    string CategoryLabel,
    string PtBrText,
    bool LibrasCovered,
    string? LibrasVideoUrl,
    string? LibrasCaptionVttUrl,
    string LibrasGlossSummary,
    string AslSeparateNotes,
    IReadOnlyList<string> PracticeConceptIds,
    bool IsAmbiguous = false);

/// <summary>
/// Curated catalog of 24 low-risk complete sentences across Greetings, Information Requests, and Campus Orientation,
/// pairing reviewed 2D Libras video demonstrations (when WebGL is unavailable or disabled) with Tutor sign practice links.
/// </summary>
public static class PhraseValidationCatalog
{
    private const string AslIndependentNote =
        "ASL é uma língua independente com gramática e material próprios; aguarda coleta e revisão com sinalizantes surdos fluentes em ASL (WFD/WASLI).";

    public static IReadOnlyList<PhraseCatalogEntry> Entries { get; } =
    [
        // 1. Apresentação e Cumprimentos (8)
        new(
            Id: "greet-hello",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Olá, tudo bem?",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "OLÁ TUDO BEM",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["GREETING_HELLO"]),
        new(
            Id: "greet-student",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Bom dia, eu sou estudante",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "BOM DIA EU ESTUDANTE",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["GREETING_HELLO", "NOUN_STUDENT"]),
        new(
            Id: "greet-thanks",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Muito obrigado pela ajuda",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "OBRIGADO VOCÊ AJUDAR EU",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["COURTESY_THANK_YOU", "VERB_HELP"]),
        new(
            Id: "greet-sorry-not-understand",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Desculpa, não entendi",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "DESCULPA NÃO ENTENDER",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["COURTESY_SORRY", "VERB_UNDERSTAND"]),
        new(
            Id: "greet-wait-please",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Pode esperar, por favor?",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "PODER ESPERAR POR FAVOR",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_WAIT", "COURTESY_PLEASE"]),
        new(
            Id: "greet-know-help",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Eu sei ajudar você",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "EU SABER AJUDAR VOCÊ",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "greet-yes-understand",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Sim, eu entendi",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "SIM EU ENTENDER",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["RESPONSE_YES", "VERB_UNDERSTAND"]),
        new(
            Id: "greet-talk",
            Category: "greeting",
            CategoryLabel: "Apresentação",
            PtBrText: "Boa tarde, preciso conversar",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "BOA TARDE PRECISAR CONVERSAR",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["GREETING_HELLO", "VERB_TELL"]),

        // 2. Pedir Informação e Atendimento (8)
        new(
            Id: "info-want-water",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Quero água, por favor",
            LibrasCovered: true,
            LibrasVideoUrl: "assets/videos/sinais/quero-agua-por-favor.webm",
            LibrasCaptionVttUrl: "assets/videos/sinais/quero-agua-por-favor.vtt",
            LibrasGlossSummary: "EU QUERER ÁGUA POR FAVOR",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_WANT", "NOUN_WATER"]),
        new(
            Id: "info-not-want-water",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Não quero água",
            LibrasCovered: true,
            LibrasVideoUrl: "assets/videos/sinais/nao-quero-agua.webm",
            LibrasCaptionVttUrl: "assets/videos/sinais/nao-quero-agua.vtt",
            LibrasGlossSummary: "NÃO QUERER ÁGUA",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_WANT", "NOUN_WATER"]),
        new(
            Id: "info-i-help-you",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Eu te ajudo",
            LibrasCovered: true,
            LibrasVideoUrl: "assets/videos/sinais/eu-te-ajudo.webm",
            LibrasCaptionVttUrl: "assets/videos/sinais/eu-te-ajudo.vtt",
            LibrasGlossSummary: "EU AJUDAR VOCÊ",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "info-you-help-me",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Você me ajuda?",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "VOCÊ AJUDAR EU",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "info-doctor-medicine",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Preciso de médico e remédio",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "PRECISAR MÉDICO REMÉDIO",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_NEED", "NOUN_DOCTOR"]),
        new(
            Id: "info-headache",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Estou com dor de cabeça",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "EU DOR CABEÇA",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["SYMPTOM_PAIN", "NOUN_HEAD"]),
        new(
            Id: "info-better-thanks",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Estou melhor, obrigado",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "MELHOR OBRIGADO",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["COURTESY_THANK_YOU"]),
        new(
            Id: "info-bank-ambiguous",
            Category: "info",
            CategoryLabel: "Pedir informação",
            PtBrText: "Vou ao banco",
            LibrasCovered: false,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "Termo ambíguo: exige escolher sentido antes de sinalizar",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: [],
            IsAmbiguous: true),

        // 3. Orientação no Campus (8)
        new(
            Id: "campus-bathroom",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Olá, onde fica o banheiro?",
            LibrasCovered: true,
            LibrasVideoUrl: "assets/videos/sinais/ola-onde-fica-o-banheiro.webm",
            LibrasCaptionVttUrl: "assets/videos/sinais/ola-onde-fica-o-banheiro.vtt",
            LibrasGlossSummary: "OLÁ ONDE BANHEIRO",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["GREETING_HELLO"]),
        new(
            Id: "campus-class-help",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Sou aluno e preciso de ajuda na aula",
            LibrasCovered: true,
            LibrasVideoUrl: "assets/videos/sinais/preciso-de-ajuda-na-aula.webm",
            LibrasCaptionVttUrl: "assets/videos/sinais/preciso-de-ajuda-na-aula.vtt",
            LibrasGlossSummary: "ALUNO PRECISAR AJUDAR AULA",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "campus-noise",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Há muito barulho aqui",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "HAVER BARULHO AQUI",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["GREETING_HELLO"]),
        new(
            Id: "campus-work-home",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Preciso trabalhar em casa",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "EU PRECISAR TRABALHAR CASA",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["NOUN_WORK", "NOUN_HOME"]),
        new(
            Id: "campus-sister-helps-brother",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Minha irmã ajuda meu irmão",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "MINHA IRMÃ AJUDAR MEU IRMÃO",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "campus-brother-helps-sister",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "Meu irmão ajuda minha irmã",
            LibrasCovered: true,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "MEU IRMÃO AJUDAR MINHA IRMÃ",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: ["VERB_HELP"]),
        new(
            Id: "campus-meeting-14h",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "A reunião é às 14h",
            LibrasCovered: false,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "REUNIÃO 1 4 HORAS",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: []),
        new(
            Id: "campus-meeting-15h",
            Category: "campus",
            CategoryLabel: "Campus",
            PtBrText: "A reunião é às 15h",
            LibrasCovered: false,
            LibrasVideoUrl: null,
            LibrasCaptionVttUrl: null,
            LibrasGlossSummary: "REUNIÃO 1 5 HORAS",
            AslSeparateNotes: AslIndependentNote,
            PracticeConceptIds: []),
    ];

    public static PhraseCatalogEntry? FindMatchingEntry(string rawText, string targetSignLocale)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return null;
        }

        if (!string.Equals(targetSignLocale, "LIBRAS-BR", StringComparison.OrdinalIgnoreCase))
        {
            // These videos are for LIBRAS-BR only; do not imply regional coverage.
            return null;
        }

        string normalizedInput = NormalizeComparable(rawText);
        return Entries.FirstOrDefault(e =>
            (!rawText.Contains('?') || e.PtBrText.Contains('?')) &&
            string.Equals(NormalizeComparable(e.PtBrText), normalizedInput, StringComparison.Ordinal));
    }

    private static string NormalizeComparable(string text)
    {
        string decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(decomposed.Length);
        bool prevSpace = false;

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
            else if (char.IsWhiteSpace(ch) && !prevSpace && sb.Length > 0)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        return sb.ToString().Trim();
    }
}
