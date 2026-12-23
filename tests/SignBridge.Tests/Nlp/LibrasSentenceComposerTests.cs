using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class LibrasSentenceComposerTests
{
    [Theory]
    [InlineData("EU QUERER ÁGUA", "Eu quero água.")]
    [InlineData("QUERER ÁGUA", "Quero água.")]
    [InlineData("EU PRECISAR AJUDAR", "Eu preciso de ajuda.")]
    [InlineData("PRECISAR MÉDICO", "Preciso de médico.")]
    [InlineData("EU GOSTAR COMER PIZZA", "Eu gosto de comer pizza.")]
    [InlineData("EU IR HOSPITAL", "Eu vou para o hospital.")]
    [InlineData("EU IR CASA", "Eu vou para casa.")]
    [InlineData("NÓS QUERER COMER", "Nós queremos comer.")]
    [InlineData("EU QUERER FALAR GERENTE", "Eu quero falar com o gerente.")]
    [InlineData("FALTAR ÁGUA", "Falta água.")]
    [InlineData("COMPRAR ÁGUA", "Comprar água.")]
    public void Compose_VerbsAndTheirObjects_ShouldReadLikePortuguese(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU QUERER NÃO", "Eu não quero.")]
    [InlineData("EU TER DINHEIRO NÃO", "Eu não tenho dinheiro.")]
    [InlineData("QUERER_NÃO ÁGUA", "Não quero água.")]
    [InlineData("EU NÃO_PODER ESPERAR", "Eu não posso esperar.")]
    [InlineData("NÃO_SABER", "Não sei.")]
    [InlineData("EU NUNCA_VER MAR", "Eu nunca vejo mar.")]
    [InlineData("NÃO", "Não.")]
    public void Compose_NotSignedAfterOrInsideTheVerb_ShouldComeBeforeIt(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("ONTEM EU COMPRAR CARRO", "Ontem eu comprei carro.")]
    [InlineData("AMANHÃ EU TRABALHAR", "Amanhã eu vou trabalhar.")]
    [InlineData("EU PERDER CARTÃO", "Eu perdi o cartão.")]
    [InlineData("ESQUECER SENHA", "Esqueci a senha.")]
    [InlineData("EU JÁ PAGAR", "Eu já paguei.")]
    [InlineData("JÁ CHEGAR", "Já chegou.")]
    [InlineData("EU JÁ SABER", "Eu já sei.")]
    public void Compose_SignsThatSayWhen_ShouldChangeTheVerb(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("ONDE BANHEIRO", "Onde fica o banheiro?")]
    [InlineData("FARMÁCIA ONDE", "Onde fica a farmácia?")]
    [InlineData("ONDE MEU DOCUMENTO", "Onde está meu documento?")]
    [InlineData("NOME VOCÊ QUAL", "Qual é o seu nome?")]
    [InlineData("QUANTO CUSTAR", "Quanto custa?")]
    [InlineData("VOCÊ QUERER O_QUE", "O que você quer?")]
    [InlineData("QUEM VOCÊ", "Quem é você?")]
    [InlineData("HORA QUAL", "Que horas são?")]
    [InlineData("CONTA PAGAR ONDE", "Onde pagar conta?")]
    [InlineData("PODER AJUDAR", "Pode ajudar?")]
    public void Compose_QuestionWordAnywhere_ShouldComeFirst(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU FOME", "Eu estou com fome.")]
    [InlineData("EU DOR CABEÇA", "Eu estou com dor de cabeça.")]
    [InlineData("HOJE EU CANSADO", "Hoje eu estou cansado.")]
    [InlineData("EU SURDO", "Eu sou surdo.")]
    [InlineData("MEU MÃE DOENTE", "Minha mãe está doente.")]
    [InlineData("CONTA MEU", "Minha conta.")]
    [InlineData("EU NOME Ana", "Meu nome é Ana.")]
    public void Compose_WithoutAVerb_ShouldAddSerOrEstar(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("1S_AJUDAR_2S", "Eu ajudo você.")]
    [InlineData("2S_AJUDAR_1S", "Você me ajuda.")]
    [InlineData("2S_DAR_1S ÁGUA", "Você me dá água.")]
    public void Compose_VerbThatMovesBetweenPeople_ShouldSayWhoDoesItToWhom(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("BOM_DIA EU QUERER PAGAR CONTA", "Bom dia, eu quero pagar conta.")]
    [InlineData("PODER REPETIR POR_FAVOR", "Pode repetir, por favor?")]
    [InlineData("OBRIGADO", "Obrigado.")]
    public void Compose_Courtesies_ShouldBeSetApart(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Theory]
    [InlineData("MEU NOME *Gabriel", "Meu nome é Gabriel.")]
    [InlineData("EU NOME *Ana *Silva", "Meu nome é Ana Silva.")]
    [InlineData("MEU NOME *valdir", "Meu nome é valdir.")] // it only looks like a verb
    [InlineData("*Ana COMPRAR CARRO", "Ana compra carro.")]
    [InlineData("EU MORAR *Salvador", "Eu moro em Salvador.")]
    [InlineData("EU IR *Salvador", "Eu vou para Salvador.")]
    [InlineData("EU QUERER FALAR *Ana", "Eu quero falar com Ana.")]
    [InlineData("ONDE *Salvador", "Onde fica Salvador?")]
    public void Compose_WordsSpelledWithTheHand_ShouldBeTakenAsNames(string signs, string expected) =>
        Compose(signs).Should().Be(expected);

    [Fact]
    public void Compose_SignsNoRuleCovers_ShouldStayAsSigned()
    {
        Compose("BANCO CARTÃO SENHA").Should().Be("Banco cartão senha.");
        LibrasSentenceComposer.Compose([]).Should().BeEmpty();
    }

    [Fact]
    public void Compose_ShouldGoByHowTheListWritesTheSign()
    {
        LibrasSentenceComposer.Compose([new("ELE", "ele"), new("TRABALHO", "trabalhar"), new("AQUI", "aqui")])
            .Should().Be("Ele trabalha aqui.");
        LibrasSentenceComposer.Compose([new("EU", "eu"), new("LIMPAR", "limpar"), new("SALA_DE_JANTAR", "sala de jantar")])
            .Should().Be("Eu limpo sala de jantar.");
    }

    [Theory]
    [InlineData("conhecer", "conheço", "conhece", "conheci")]
    [InlineData("chegar", "chego", "chega", "cheguei")]
    [InlineData("começar", "começo", "começa", "comecei")]
    [InlineData("dirigir", "dirijo", "dirige", "dirigi")]
    [InlineData("conseguir", "consigo", "consegue", "consegui")]
    [InlineData("traduzir", "traduzo", "traduz", "traduzi")]
    [InlineData("concluir", "concluo", "conclui", "concluí")]
    [InlineData("sair", "saio", "sai", "saí")]
    [InlineData("passear", "passeio", "passeia", "passeei")]
    [InlineData("agredir", "agrido", "agride", "agredi")]
    [InlineData("manter", "mantenho", "mantém", "mantive")]
    [InlineData("propor", "proponho", "propõe", "propus")]
    public void Conjugate_ShouldFollowTheSpellingRules(string infinitive, string i, string you, string past)
    {
        PortugueseVerb.IsInfinitive(infinitive).Should().BeTrue();
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Present).Should().Be(i);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Present).Should().Be(you);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Past).Should().Be(past);
    }

    [Theory]
    [InlineData("mulher")]
    [InlineData("celular")]
    [InlineData("professor")]
    [InlineData("dor")]
    [InlineData("água")]
    [InlineData("Uber")]
    [InlineData("sala de jantar")]
    public void IsInfinitive_NounsThatLookLikeVerbs_ShouldBeFalse(string noun) =>
        PortugueseVerb.IsInfinitive(noun).Should().BeFalse();

    private static string Compose(string signs) => LibrasSentenceComposer.Compose(
        [.. signs.Split(' ').Select(static gloss => gloss[0] == '*'
            ? new LibrasWord(string.Join('-', gloss[1..].ToUpperInvariant().ToCharArray()), gloss[1..], Spelled: true)
            : new LibrasWord(
                gloss.ToUpperInvariant(),
                gloss.Any(char.IsLower) ? gloss : gloss.Replace('_', ' ').ToLowerInvariant()))]);
}
