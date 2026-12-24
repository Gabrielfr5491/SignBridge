using System.Text.RegularExpressions;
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

    [Theory]
    [InlineData("1P_AJUDAR_2S", "Nós ajudamos você.")]
    [InlineData("2S_AJUDAR_1P", "Você nos ajuda.")]
    [InlineData("1S_AJUDAR_3S", "Eu ajudo essa pessoa.")]
    [InlineData("3S_DAR_3S", "Essa pessoa dá a outra.")]
    [InlineData("1S_DAR_2S ÁGUA", "Eu dou água a você.")]
    [InlineData("VOCÊ 2S_AJUDAR_1S", "Você me ajuda.")]
    [InlineData("*Tom 3S_DAR_1S", "Tom me dá.")]
    [InlineData("MEU PAI 3S_AJUDAR_1S", "Meu pai me ajuda.")]
    [InlineData("1S_AJUDAR_3S *Tom", "Eu ajudo Tom.")]
    [InlineData("MEU PAI 1S_AJUDAR_3S", "Eu ajudo meu pai.")]
    [InlineData("ONTEM 2S_AVISAR_1S", "Ontem você me avisou.")]
    [InlineData("JÁ 1S_AVISAR_2S", "Eu já avisei você.")]
    [InlineData("2S_AJUDAR_1S NÃO", "Você não me ajuda.")]
    [InlineData("NÃO 2S_AJUDAR_1S", "Você não me ajuda.")]
    [InlineData("PODER 2S_AJUDAR_1S", "Pode me ajudar?")]
    [InlineData("VOCÊ PODER 2S_AJUDAR_1S", "Você pode me ajudar?")]
    [InlineData("EU QUERER 1S_AJUDAR_2S", "Eu quero ajudar você.")]
    [InlineData("2S_MANDAR_1S", "Você manda em mim.")]
    [InlineData("2S_OLHAR_1S", "Você olha para mim.")]
    public void Compose_SignThatSaysWhoDoesItToWhom_ShouldPutEachOneInPlace(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU QUERER 2S_AJUDAR_1S", "Eu quero que você me ajude.")]
    [InlineData("EU PRECISAR 2S_RESPONDER_1S", "Eu preciso que você me responda.")]
    [InlineData("EU QUERER VOCÊ VIR", "Eu quero que você venha.")]
    [InlineData("EU QUERER ELE PAGAR", "Eu quero que ele pague.")]
    public void Compose_WishAboutSomebodyElse_ShouldUseTheSubjunctive(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("NÃO_PODER", "Não posso.")]
    [InlineData("EU NÃO_PODER ESPERAR", "Eu não posso esperar.")]
    [InlineData("ELE NÃO_SABER", "Ele não sabe.")]
    [InlineData("VOCÊ NÃO_ACEITAR", "Você não aceita.")]
    [InlineData("EU NÃO NÃO_PODER", "Eu não posso.")]
    [InlineData("EU NÃO_PODER NÃO", "Eu não posso.")]
    [InlineData("NÃO_CAPAZ", "Não é capaz.")]
    [InlineData("EU NÃO_CAPAZ", "Eu não sou capaz.")]
    [InlineData("EU NÃO_PREOCUPAR", "Eu não me preocupo.")]
    [InlineData("NÃO EU QUERER ÁGUA", "Não, eu quero água.")]
    public void Compose_SignThatAlreadyDenies_ShouldFollowTheSubject(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU MUITO CANSADO", "Eu estou muito cansado.")]
    [InlineData("EU CANSADO MUITO", "Eu estou muito cansado.")]
    [InlineData("EU FOME MUITO", "Eu estou com muita fome.")]
    [InlineData("CANSADO(+)", "Muito cansado.")]
    [InlineData("EU CANSADO(+)", "Eu estou muito cansado.")]
    [InlineData("EU FOME(+)", "Eu estou com muita fome.")]
    [InlineData("EU GOSTAR MUITO", "Eu gosto muito.")]
    [InlineData("VOCÊ MAIS ALTA 2S_DO_QUE_1S", "Você é mais alto do que eu.")]
    [InlineData("MUITO PESSOA", "Muitas pessoas.")]
    [InlineData("OBRIGADO MUITO", "Muito obrigado.")]
    public void Compose_HowMuch_ShouldComeBeforeWhatItIsAbout(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("ELA CANSADO", "Ela está cansada.")]
    [InlineData("MEU MÃE CANSADO", "Minha mãe está cansada.")]
    [InlineData("NÓS SURDO", "Nós somos surdos.")]
    [InlineData("ELES PROFESSOR", "Eles são professores.")]
    [InlineData("ELA PROFESSOR", "Ela é professora.")]
    [InlineData("EU QUERER CASA BONITO", "Eu quero casa bonita.")]
    [InlineData("CANSADO EU", "Eu estou cansado.")]
    [InlineData("*Ana DOENTE", "Ana está doente.")]
    [InlineData("MEU PAIS SURDO", "Meus pais são surdos.")]
    [InlineData("MEU ÁGUA FRIO", "Minha água está fria.")]
    [InlineData("EU DOENTE NÃO", "Eu não estou doente.")]
    public void Compose_WordsAboutSomebody_ShouldAgreeWithThem(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU TOMAR_BANHO", "Eu tomo banho.")]
    [InlineData("ONTEM EU ESCOVAR_DENTE", "Ontem eu escovei os dentes.")]
    [InlineData("EU QUERER TOMAR_BANHO", "Eu quero tomar banho.")]
    [InlineData("ELE EMBORA NÃO", "Ele não vai embora.")]
    [InlineData("VOCÊ MORAR_ONDE", "Onde você mora?")]
    [InlineData("VOCÊ CASA ONDE", "Onde você mora?")]
    public void Compose_SignForAWholeAction_ShouldChangeOnlyItsVerb(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU ACOSTUMAR", "Eu me acostumo.")]
    [InlineData("EU QUERER APRESENTAR&COMPARECER", "Eu quero me apresentar.")]
    [InlineData("EU SENTIR MAL", "Eu me sinto mal.")]
    [InlineData("EU LESÃO", "Eu me machuquei.")]
    [InlineData("EU LESÃO PÉ", "Eu machuquei o pé.")]
    public void Compose_ActionDoneToOneself_ShouldSayIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("HAVER PROBLEMA", "Tem problema.")]
    [InlineData("EU HAVER DINHEIRO", "Eu tenho dinheiro.")]
    [InlineData("ONTEM HAVER REUNIÃO", "Ontem teve reunião.")]
    [InlineData("HAVER VAGA NÃO", "Não tem vaga.")]
    public void Compose_ThereIs_ShouldBecomeToHaveWhenSomebodyHasIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("QUANTO FILHO VOCÊ TER", "Quantos filhos você tem?")]
    [InlineData("VOCÊ TER FILHO QUANTO", "Quantos filhos você tem?")]
    [InlineData("QUANTO ÁGUA", "Quanta água?")]
    [InlineData("QUANTO TEMPO DEMORAR", "Quanto tempo demora?")]
    [InlineData("PREÇO QUANTO", "Qual é o preço?")]
    [InlineData("REMÉDIO CUSTO QUANTO", "Quanto custa o remédio?")]
    [InlineData("MÉDICO CHEGAR QUANDO", "Quando chega o médico?")]
    [InlineData("QUERER O_QUE", "O que quer?")]
    [InlineData("ONDE VOCÊ", "Onde você está?")]
    [InlineData("ISSO O_QUE", "O que é isso?")]
    [InlineData("QUANDO REUNIÃO", "Quando é a reunião?")]
    [InlineData("CARRO DE_QUEM", "De quem é o carro?")]
    [InlineData("SUA_IDADE QUAL", "Qual é a sua idade?")]
    [InlineData("QUAL_É_O_SEU_NOME", "Qual é o seu nome?")]
    [InlineData("OI TUDO_BEM", "Oi, tudo bem?")]
    [InlineData("OI COMO_VAI_VOCÊ", "Oi, como vai você?")]
    public void Compose_QuestionAboutAThing_ShouldTakeTheThingWithIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("FUTURO EU VIAJAR", "Eu vou viajar.")]
    [InlineData("AMANHÃ EU OCUPADA", "Amanhã eu vou estar ocupado.")]
    [InlineData("SEMANA ÉPOCA EU TRABALHO", "Semana passada eu trabalhei.")]
    public void Compose_SignOnlyForTheTime_ShouldBecomeTheTense(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU CASA BR", "Eu moro no Brasil.")]
    [InlineData("EU NASCER BAHIA", "Eu nasci na Bahia.")]
    [InlineData("EU IR INSS", "Eu vou para o INSS.")]
    [InlineData("EU GOSTAR MEU TRABALHO", "Eu gosto do meu trabalho.")]
    [InlineData("EU QUERER FALAR PROBLEMA", "Eu quero falar sobre o problema.")]
    [InlineData("CARTÃO EU PERDER", "Eu perdi o cartão.")]
    [InlineData("EU QUERER ÁGUA EU PAGAR CARTÃO", "Eu quero água, eu pago cartão.")]
    public void Compose_PlaceOrPerson_ShouldTakeItsArticle(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("BANCO ABRIR QUE_HORA", "Que horas abre o banco?")]
    [InlineData("VOCÊ PRECISAR O_QUE", "Do que você precisa?")]
    [InlineData("VOCÊ CONVERSA QUEM", "Com quem você conversa?")]
    [InlineData("VOCÊ IR ONDE", "Aonde você vai?")]
    [InlineData("QUANTO VEZ DIA TOMAR REMÉDIO", "Quantas vezes por dia tomar remédio?")]
    [InlineData("VOCÊ SABER ONDE BANHEIRO", "Você sabe onde fica o banheiro?")]
    [InlineData("EU SABER_NÃO ONDE BANHEIRO", "Eu não sei onde fica o banheiro.")]
    [InlineData("EU QUERER SABER QUANTO CUSTO", "Eu quero saber quanto custa.")]
    public void Compose_QuestionWordWithAVerb_ShouldTakeWhatTheVerbAsksFor(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("VOCÊ SABER LIBRAS", "Você sabe Libras?")]
    [InlineData("VOCÊ TER CARTÃO", "Você tem cartão?")]
    [InlineData("VOCÊ TER_NÃO CARTÃO", "Você não tem cartão.")]
    [InlineData("VOCÊ TER RAZÃO", "Você tem razão.")]
    [InlineData("VOCÊ PRECISAR PAGAR", "Você precisa pagar.")]
    public void Compose_WhatOnlyTheOtherPersonKnows_ShouldBeAsked(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("SE VOCÊ QUERER EU AJUDAR", "Se você quiser, eu ajudo.")]
    [InlineData("SE EU DOENTE EU IR HOSPITAL", "Se eu estiver doente, eu vou para o hospital.")]
    [InlineData("QUANDO EU CHEGAR CASA 1S_AVISAR_2S", "Quando eu chegar em casa, eu aviso você.")]
    [InlineData("EU QUERER IR MAS NÃO_PODER", "Eu quero ir, mas não posso.")]
    [InlineData("EU IR NÃO POR_QUE EU DOENTE", "Eu não vou porque eu estou doente.")]
    [InlineData("EU TOMAR_BANHO DEPOIS COMER", "Eu tomo banho, depois como.")]
    [InlineData("EU CANSADO FOME", "Eu estou cansado e com fome.")]
    [InlineData("EU CANSADO TRABALHO", "Eu estou cansado de trabalhar.")]
    [InlineData("EU IR BANCO PAGAR CONTA", "Eu vou para o banco pagar conta.")]
    [InlineData("EU PRECISAR INTÉRPRETE CONVERSA MÉDICO", "Eu preciso de intérprete para conversar com o médico.")]
    [InlineData("EU PERDER CARTÃO QUERER CANCELAR", "Eu perdi o cartão, quero cancelar.")]
    [InlineData("EU ACHAR ELE DOENTE", "Eu acho que ele está doente.")]
    public void Compose_MoreThanOneClause_ShouldJoinThem(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("SEGUNDA EU TRABALHO", "Na segunda-feira eu trabalho.")]
    [InlineData("EU VIAJAR SÁBADO", "Eu viajo no sábado.")]
    [InlineData("EU VIAJAR JANEIRO", "Eu viajo em janeiro.")]
    [InlineData("EU TRABALHO MANHÃ", "Eu trabalho de manhã.")]
    [InlineData("SEMANA PASSADA EU VIAJAR", "Semana passada eu viajei.")]
    [InlineData("EU VIAJAR DIA 2 5", "Eu viajo no dia 25.")]
    [InlineData("EU VIAJAR 5 DIA", "Eu viajo 5 dias.")]
    [InlineData("ONTEM EU DOENTE", "Ontem eu estava doente.")]
    [InlineData("ONTEM EU QUERER VIAJAR", "Ontem eu queria viajar.")]
    [InlineData("AMANHÃ EU TER REUNIÃO", "Amanhã eu tenho reunião.")]
    [InlineData("EU DOR DESDE ONTEM", "Eu estou com dor desde ontem.")]
    public void Compose_WordsForWhen_ShouldTakeTheirPreposition(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU MÃE DOENTE", "Minha mãe está doente.")]
    [InlineData("EU PROFESSOR TRABALHO ESCOLA", "Eu sou professor, trabalho na escola.")]
    [InlineData("MEU PAI HOSPITAL", "Meu pai está no hospital.")]
    [InlineData("MEU PAI PROFESSOR", "Meu pai é professor.")]
    [InlineData("VOCÊ MEU AMIGO", "Você é meu amigo.")]
    [InlineData("EU FILHO 2", "Eu tenho 2 filhos.")]
    [InlineData("LUZ FALTAR", "Falta luz.")]
    [InlineData("MÉDICO CHEGAR", "O médico chegou.")]
    [InlineData("EU CONHECER NINGUÉM", "Eu não conheço ninguém.")]
    public void Compose_PeopleAndThingsWithoutAPronoun_ShouldStillSayWhoAndWhat(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU PRECISAR NOTA FISCAL", "Eu preciso de nota fiscal.")]
    [InlineData("EU TER PROBLEMA RESPIRATÓRIO", "Eu tenho problema respiratório.")]
    [InlineData("EU QUERER ASSISTÊNCIA JURÍDICA", "Eu quero assistência jurídica.")]
    [InlineData("PROBLEMA JURÍDICA", "Problema jurídico.")]
    [InlineData("MEU DOCUMENTO ANTIGA", "Meu documento é antigo.")]
    [InlineData("CASA ANTIGA", "Casa antiga.")]
    [InlineData("EU QUERER CONSULTA MÉDICO", "Eu quero consulta médica.")]
    [InlineData("HOSPITAL MÉDICO ATENDER", "No hospital, o médico atende.")]
    [InlineData("EU ESTUDAR ESCOLA SURDO", "Eu estudo na escola de surdos.")]
    [InlineData("PROFESSOR SURDO", "Professor surdo.")]
    [InlineData("ELA LÍDER", "Ela é líder.")]
    public void Compose_WordsThatDescribeAThing_ShouldFollowIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU ALERGIA REMÉDIO", "Eu tenho alergia a remédio.")]
    [InlineData("MEU MÃE DIABETES", "Minha mãe tem diabetes.")]
    [InlineData("MEU FILHO ASMA NÃO", "Meu filho não tem asma.")]
    [InlineData("VOCÊ TER ALERGIA", "Você tem alergia?")]
    [InlineData("EU ALERGIA MUITO", "Eu tenho muita alergia.")]
    [InlineData("EU FEBRE", "Eu estou com febre.")]
    public void Compose_IllnessThatLasts_ShouldBeHad(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU DIFÍCIL ENTENDER", "Para mim é difícil entender.")]
    [InlineData("ELA FÁCIL APRENDER", "Para ela é fácil aprender.")]
    [InlineData("DIFÍCIL ENTENDER", "Difícil entender.")]
    [InlineData("VOCÊ LEVAR DOCUMENTO BANCO", "Você leva documento para o banco.")]
    [InlineData("AMBULÂNCIA LEVAR HOSPITAL", "A ambulância leva para o hospital.")]
    [InlineData("REMÉDIO QUANTO", "Remédio, quanto?")]
    [InlineData("QUANTO REMÉDIO", "Quantos remédios?")]
    [InlineData("PESSOA QUANTO", "Quantas pessoas?")]
    [InlineData("TEMPO QUANTO", "Quanto tempo?")]
    [InlineData("EU QUERER REMÉDIO DOR", "Eu quero remédio para dor.")]
    [InlineData("EU PRECISAR REMÉDIO PARA DOR_CABEÇA", "Eu preciso de remédio para dor de cabeça.")]
    [InlineData("VACINA GRIPE", "Vacina contra gripe.")]
    [InlineData("EXAME DIABETES", "Exame de diabetes.")]
    [InlineData("CRIANÇA FEBRE", "Criança com febre.")]
    [InlineData("EU SEM DINHEIRO", "Eu estou sem dinheiro.")]
    [InlineData("MEU FILHO COM FEBRE", "Meu filho está com febre.")]
    [InlineData("REMÉDIO EU PRECISAR COMPRAR", "Eu preciso comprar remédio.")]
    [InlineData("MÉDICO EU QUERER FALAR", "Eu quero falar com o médico.")]
    [InlineData("BANCO EU PRECISAR IR", "Eu preciso ir para o banco.")]
    [InlineData("BANCO EU PRECISAR DOCUMENTO", "No banco, eu preciso de documento.")]
    [InlineData("LIBRAS FÁCIL APRENDER", "Libras é fácil de aprender.")]
    [InlineData("2 SURDO", "2 surdos.")]
    [InlineData("NENHUM SURDO", "Nenhum surdo.")]
    [InlineData("MEU CORAGEM", "Minha coragem.")]
    [InlineData("EU PRECISAR CORAGEM", "Eu preciso de coragem.")]
    [InlineData("EU PRECISAR MUITO PACIENTE", "Eu preciso de muita paciência.")]
    [InlineData("EU PRECISAR URGENTE", "Eu preciso urgente.")]
    [InlineData("EU GOSTAR DIFERENTE", "Eu gosto de diferente.")]
    [InlineData("MEU DOR CABEÇA", "Minha dor de cabeça.")]
    [InlineData("PRÓXIMA SEMANA EU VIAJAR", "Na próxima semana eu vou viajar.")]
    [InlineData("EU VIAJAR SEMANA PRÓXIMA", "Eu vou viajar na próxima semana.")]
    [InlineData("SEMANA PRÓXIMA", "Próxima semana.")]
    [InlineData("CASA QUINTO ANDAR&PRÉDIO", "Casa no quinto andar.")]
    [InlineData("MEU PRIMEIRO FILHO", "Meu primeiro filho.")]
    [InlineData("MEU 2 FILHO DOENTE", "Meus 2 filhos estão doentes.")]
    [InlineData("EU PRÓXIMA", "Eu sou o próximo.")]
    [InlineData("ELA ÚLTIMO", "Ela é a última.")]
    [InlineData("PRÓXIMA CONSULTA QUANDO", "Quando é a próxima consulta?")]
    [InlineData("MEU FILHO 2 DOENTE", "Meus 2 filhos estão doentes.")]
    [InlineData("ESSE 2 CARRO", "Esses 2 carros.")]
    [InlineData("EU CONSULTA QUANDO", "Quando é minha consulta?")]
    [InlineData("VOCÊ CARRO ONDE", "Onde está seu carro?")]
    [InlineData("EU BANHEIRO ONDE", "Eu, onde fica o banheiro?")]
    [InlineData("ÚLTIMO 3 MÊS EU TRABALHO MUITO", "Nos últimos 3 meses eu trabalhei muito.")]
    [InlineData("MEU SALA 3", "Minha sala 3.")]
    [InlineData("MEU FILHO 3 ANO", "Meu filho tem 3 anos.")]
    [InlineData("EU 2 FILHO DOENTE", "Meus 2 filhos estão doentes.")]
    [InlineData("VOCÊ QUANTO ANO", "Quantos anos você tem?")]
    [InlineData("SEU FILHO QUANTO ANO", "Quantos anos seu filho tem?")]
    [InlineData("VOCÊ FILHO QUANTO", "Quantos filhos você tem?")]
    [InlineData("SEU PAI TELEFONE QUAL", "Qual é o telefone do seu pai?")]
    [InlineData("PREÇO REMÉDIO QUANTO", "Qual é o preço do remédio?")]
    [InlineData("SE", "Se.")]
    [InlineData("EU QUERER MAS", "Eu quero, mas.")]
    public void Compose_WhatOneSignLeavesOut_ShouldBeSaidWithoutGuessing(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU GOSTAR DISSO", "Eu gosto disso.")]
    [InlineData("EU PRECISAR DESTE DOCUMENTO", "Eu preciso deste documento.")]
    [InlineData("EU PRECISAR DESSE CARTEIRA", "Eu preciso dessa carteira.")]
    [InlineData("EU SAIR DAQUI", "Eu saio daqui.")]
    [InlineData("ELA FALAR DELE", "Ela fala dele.")]
    [InlineData("DEPENDE", "Depende.")]
    [InlineData("ISSO DEPENDE", "Isso depende.")]
    [InlineData("REMÉDIO CONTÉM ÁLCOOL", "O remédio contém álcool.")]
    [InlineData("APESAR CHUVA EU IR", "Apesar da chuva, eu vou.")]
    [InlineData("QUINTO ANDAR&PRÉDIO", "Quinto andar.")]
    public void Compose_WordsMadeOfTwo_ShouldTakeTheRightPlace(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU TER 2 BANNER", "Eu tenho 2 banners.")]
    [InlineData("EU TER 2 BÊNÇÃO", "Eu tenho 2 bênçãos.")]
    [InlineData("MEU COLHER", "Minha colher.")]
    [InlineData("ESSE VAN", "Essa van.")]
    [InlineData("MEU CHAMINÉ", "Minha chaminé.")]
    [InlineData("EU TRABALHO 3 ANO", "Eu trabalho 3 anos.")]
    [InlineData("ANOS_TRÊS EU TRABALHO", "Três anos eu trabalho.")]
    public void Compose_NounsWhoseEndingDoesNotTell_ShouldStillAgree(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU FECHAR&PORTA", "Eu fecho.")]
    public void Compose_WhatIsInBrackets_ShouldOnlyTellTheSignsApart(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Fact]
    public void Compose_EachSignThatSaysWhoDoesItToWhomAlone_ShouldReadAsInTheList()
    {
        KeyValuePair<string, string>[] signs = [.. SignTexts.Portuguese.Where(static sign =>
            Regex.IsMatch(sign.Key, "^[123][SP]_.+_[123][SP]$"))];

        signs.Should().HaveCountGreaterThan(70);
        signs.Select(static sign => LibrasSentenceComposer.Compose([new(sign.Key, sign.Value)]))
            .Should().Equal(signs.Select(static sign => $"{char.ToUpperInvariant(sign.Value[0])}{sign.Value[1..]}."));
    }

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
    [InlineData("dispor", "disponho", "dispõe", "dispus")]
    [InlineData("reter", "retenho", "retém", "retive")]
    [InlineData("intervir", "intervenho", "intervém", "intervim")]
    [InlineData("rever", "revejo", "revê", "revi")]
    [InlineData("requerer", "requeiro", "requer", "requeri")]
    [InlineData("roer", "roo", "rói", "roí")]
    [InlineData("conferir", "confiro", "confere", "conferi")]
    [InlineData("engolir", "engulo", "engole", "engoli")]
    [InlineData("consumir", "consumo", "consome", "consumi")]
    [InlineData("incendiar", "incendeio", "incendeia", "incendiei")]
    public void Conjugate_ShouldFollowTheSpellingRules(string infinitive, string i, string you, string past)
    {
        PortugueseVerb.IsInfinitive(infinitive).Should().BeTrue();
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Present).Should().Be(i);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Present).Should().Be(you);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Past).Should().Be(past);
    }

    [Theory]
    [InlineData("ajuizar", "ajuízo", "ajuíza", "ajuizei")]
    [InlineData("arruinar", "arruíno", "arruína", "arruinei")]
    [InlineData("saudar", "saúdo", "saúda", "saudei")]
    [InlineData("causar", "causo", "causa", "causei")]
    [InlineData("convergir", "convirjo", "converge", "convergi")]
    [InlineData("reaver", "recupero", "recupera", "reouve")]
    [InlineData("desaguar", "deságuo", "deságua", "desaguei")]
    public void Conjugate_VerbsThatFewRulesCover_ShouldBeSaidAsPeopleSayThem(string infinitive, string i, string you, string past)
    {
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Present).Should().Be(i);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Present).Should().Be(you);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.I, PortugueseTense.Past).Should().Be(past);
    }

    [Theory]
    [InlineData("ajudar", "ajude", "ajudemos")]
    [InlineData("pagar", "pague", "paguemos")]
    [InlineData("começar", "comece", "comecemos")]
    [InlineData("passear", "passeie", "passeemos")]
    [InlineData("fazer", "faça", "façamos")]
    [InlineData("dormir", "durma", "durmamos")]
    [InlineData("vir", "venha", "venhamos")]
    [InlineData("ir", "vá", "vamos")]
    [InlineData("ser", "seja", "sejamos")]
    public void Conjugate_WhatSomebodyWishes_ShouldBeTheSubjunctive(string infinitive, string you, string we)
    {
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Wished).Should().Be(you);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.We, PortugueseTense.Wished).Should().Be(we);
    }

    [Theory]
    [InlineData("trazer", "trazer", "trazermos", "trazerem")]
    [InlineData("ir", "ir", "irmos", "irem")]
    [InlineData("pôr", "pôr", "pormos", "porem")]
    public void Conjugate_WhatIsJudged_ShouldBeTheInfinitiveOfSomebody(string infinitive, string you, string we, string they)
    {
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Judged).Should().Be(you);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.We, PortugueseTense.Judged).Should().Be(we);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.They, PortugueseTense.Judged).Should().Be(they);
    }

    [Theory]
    [InlineData("querer", "quiser", "queria")]
    [InlineData("poder", "puder", "podia")]
    [InlineData("ter", "tiver", "tinha")]
    [InlineData("vir", "vier", "vinha")]
    [InlineData("ser", "for", "era")]
    [InlineData("pagar", "pagar", "pagava")]
    [InlineData("chover", "chover", "chovia")]
    [InlineData("cair", "cair", "caía")]
    [InlineData("manter", "mantiver", "mantinha")]
    public void Conjugate_WhatIsSupposedAndWhatWasSo_ShouldHaveTheirOwnForms(string infinitive, string supposed, string was)
    {
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.Supposed).Should().Be(supposed);
        PortugueseVerb.Conjugate(infinitive, PortuguesePerson.HeOrYou, PortugueseTense.PastState).Should().Be(was);
    }

    [Theory]
    [InlineData("mulher")]
    [InlineData("celular")]
    [InlineData("professor")]
    [InlineData("dor")]
    [InlineData("água")]
    [InlineData("Uber")]
    [InlineData("sala de jantar")]
    [InlineData("hambúrguer")]
    [InlineData("altar")]
    [InlineData("vapor")]
    [InlineData("por")]
    public void IsInfinitive_NounsThatLookLikeVerbs_ShouldBeFalse(string noun) =>
        PortugueseVerb.IsInfinitive(noun).Should().BeFalse();

    [Theory]
    [InlineData("EU DÍVIDA QUANTO", "Qual é a minha dívida?")]
    [InlineData("ELE DÍVIDA QUANTO", "Qual é a dívida dele?")]
    [InlineData("QUANTIDADE FILHO VOCÊ TER", "Quantos filhos você tem?")]
    [InlineData("QUANTIDADE HORA", "Quanto tempo?")]
    [InlineData("QUANTIDADE HORA VOCÊ ESPERAR", "Quanto tempo você espera?")]
    [InlineData("QUANTIDADE GRANDE", "Quantidade grande.")]
    [InlineData("QUE VOCÊ QUERER", "O que você quer?")]
    [InlineData("QUE EU FAZER AGORA", "O que eu faço agora?")]
    [InlineData("VOCÊ PRECISAR QUE", "Do que você precisa?")]
    [InlineData("QUE REMÉDIO VOCÊ TOMAR", "Que remédio você toma?")]
    [InlineData("QUE HORA VOCÊ CHEGAR", "Que horas você chega?")]
    [InlineData("ONDE VOCÊ NOITE", "Onde você está à noite?")]
    [InlineData("ESPOSA *Tom ONDE", "Onde está a esposa de Tom?")]
    [InlineData("QUANTIDADE IDADE VOCÊ TER", "Quantos anos você tem?")]
    public void Compose_QuestionAsPeopleSignIt_ShouldAskTheSame(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU QUERER QUE VOCÊ VIR", "Eu quero que você venha.")]
    [InlineData("QUE VOCÊ ESPERAR QUE NÓS FAZER", "O que você espera que nós façamos?")]
    [InlineData("EU SABER QUE VOCÊ TER GATO", "Eu sei que você tem gato.")]
    [InlineData("EU SABER QUE ELE FAZER", "Eu sei o que ele faz.")]
    [InlineData("EU CRER QUE ELE FAZER", "Eu acredito que ele faz.")]
    [InlineData("TODOS SABER VOCÊ RICA", "Todos sabem que você é rico.")]
    [InlineData("TODO SABER", "Todos sabem.")]
    public void Compose_ThatBetweenTwoClauses_ShouldAskOnlyWhatIsMissing(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("ELE BRAVO COMIGO", "Ele está bravo comigo.")]
    [InlineData("VOCÊ QUERER IR COMIGO", "Você quer ir comigo?")]
    [InlineData("VOCÊ PODER FALAR CONOSCO", "Você pode falar conosco?")]
    [InlineData("EU SAUDADE VOCÊ", "Eu estou com saudade de você.")]
    [InlineData("*Tom BRAVO VOCÊ", "Tom está bravo com você.")]
    [InlineData("EU TRABALHO JUNTO VOCÊ", "Eu trabalho junto com você.")]
    [InlineData("ELE TRABALHO JUNTO COM MÃE", "Ele trabalha junto com a mãe.")]
    [InlineData("NÓS IR JUNTO", "Nós vamos juntos.")]
    [InlineData("*Tom EU VIAJAR JUNTO", "Tom e eu viajamos juntos.")]
    [InlineData("*Tom JUNTO FILHO", "Tom está junto com o filho.")]
    [InlineData("*Tom VOCÊ PODER VIR AMANHÃ", "Tom, você pode vir amanhã?")]
    [InlineData("VOCÊ MAIS VELHO QUE EU", "Você é mais velho do que eu.")]
    [InlineData("ELE FALAR IGUAL CRIANÇA", "Ele fala como criança.")]
    [InlineData("EU IGUAL VOCÊ", "Eu sou igual a você.")]
    [InlineData("ELE VELHO DO_QUE VOCÊ", "Ele é mais velho do que você.")]
    [InlineData("*Tom VELHO 2S_DO_QUE_1S", "Tom é mais velho do que eu.")]
    [InlineData("EU MELHOR DO_QUE ANTES", "Eu estou melhor do que antes.")]
    public void Compose_WithWhomAndLikeWhom_ShouldTakeTheirPreposition(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("EU TER CERTO", "Eu tenho certeza.")]
    [InlineData("EU NÃO_TER HORA", "Eu não tenho tempo.")]
    [InlineData("EU PRECISAR HORA", "Eu preciso de tempo.")]
    [InlineData("EU TER 1 HORA", "Eu tenho 1 hora.")]
    [InlineData("EU VONTADE COMER", "Eu estou com vontade de comer.")]
    [InlineData("EU TER VONTADE COMER", "Eu tenho vontade de comer.")]
    [InlineData("EU GOSTAR OUVINTE MÚSICA", "Eu gosto de ouvir música.")]
    [InlineData("EU OUVINTE", "Eu sou ouvinte.")]
    [InlineData("EU TELEFONE MÉDICO", "Eu ligo para o médico.")]
    [InlineData("EU TELEFONE AMANHÃ", "Eu vou ligar amanhã.")]
    [InlineData("EU PERDER TELEFONE", "Eu perdi o telefone.")]
    [InlineData("ELE GANHAR JOGO", "Ele ganha jogo.")]
    [InlineData("EU IR EMBORA", "Eu vou embora.")]
    [InlineData("EU QUERER EMBORA", "Eu quero ir embora.")]
    [InlineData("ELE DORMIR CONTINUAR", "Ele continua dormindo.")]
    [InlineData("ELE CONTINUAR CASA", "Ele continua em casa.")]
    [InlineData("EU NADAR BOM", "Eu nado bem.")]
    [InlineData("VOCÊ FALAR MUITO_BEM", "Você fala muito bem.")]
    [InlineData("ELE FALAR MUITO BOM", "Ele fala muito bem.")]
    [InlineData("VOCÊ FALAR BEM PORTUGUÊS", "Você fala bem português.")]
    [InlineData("NÓS TODO NASCER", "Nós todos nascemos.")]
    [InlineData("ESTE FASE VOCÊ PRECISAR TRAZER DOCUMENTO", "Esta etapa, você precisa trazer documento.")]
    public void Compose_SignWithMoreThanOneUse_ShouldTakeTheOneThatFits(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("POR_FAVOR REPETIR DEVAGAR", "Por favor, repita devagar.")]
    [InlineData("ESPERAR POR_FAVOR", "Espere, por favor.")]
    [InlineData("POR_FAVOR NÃO_MEXER", "Por favor, não mexa.")]
    [InlineData("POR_FAVOR 2S_AJUDAR_1S", "Por favor, me ajude.")]
    [InlineData("2S_AJUDAR_1S POR_FAVOR", "Você me ajuda, por favor?")]
    [InlineData("PODER FALAR DEVAGAR POR_FAVOR", "Pode falar devagar, por favor?")]
    [InlineData("COMPRAR ÁGUA POR_FAVOR", "Comprar água, por favor.")]
    [InlineData("PERMITA EU FALAR", "Permita que eu fale.")]
    [InlineData("DEIXAR EU VER", "Deixe que eu veja.")]
    [InlineData("DEIXAR VER", "Me deixe ver.")]
    public void Compose_Request_ShouldAskTheOtherPersonToDoIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("MUITO OBRIGADO", "Muito obrigado.")]
    [InlineData("QUE BOM", "Que bom!")]
    [InlineData("ERRADO QUE", "O que está errado?")]
    [InlineData("EU NUNCA ATRASAR", "Eu nunca me atraso.")]
    [InlineData("DESCULPA EU ATRASAR", "Desculpa, eu me atrasei.")]
    [InlineData("OBRIGADO DICA", "Obrigado pela dica.")]
    [InlineData("OBRIGADO SEU AJUDAR", "Obrigado por sua ajuda.")]
    [InlineData("OBRIGADO TUDO", "Obrigado por tudo.")]
    [InlineData("OBRIGADO ESPERAR", "Obrigado por esperar.")]
    [InlineData("OBRIGADO AJUDAR", "Obrigado pela ajuda.")]
    [InlineData("OBRIGADO 2S_AJUDAR_1S", "Obrigado por me ajudar.")]
    [InlineData("OBRIGADO MÉDICO", "Obrigado, médico.")]
    [InlineData("OBRIGADO ENTENDER", "Obrigado, entendo.")]
    [InlineData("OBRIGADO EU PRECISAR IR", "Obrigado, eu preciso ir.")]
    [InlineData("DESCULPA INCOMODAR", "Desculpa por incomodar.")]
    [InlineData("DESCULPA OCUPADA", "Desculpa, ocupado.")]
    public void Compose_ThanksAndApologies_ShouldSayWhatFor(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("MELHOR VOCÊ IR", "É melhor você ir.")]
    [InlineData("IMPORTANTE VOCÊS TRAZER DOCUMENTO", "É importante vocês trazerem documento.")]
    [InlineData("MELHOR VOCÊ NÃO_IR", "É melhor você não ir.")]
    [InlineData("HOJE FRIO(+)", "Hoje está muito frio.")]
    [InlineData("EU FÉRIAS", "Eu estou de férias.")]
    [InlineData("*Tom REUNIÃO", "Tom está em reunião.")]
    [InlineData("MÉDICO REUNIÃO", "O médico está em reunião.")]
    [InlineData("EU REUNIÃO AMANHÃ", "Eu tenho reunião amanhã.")]
    [InlineData("EU CONSULTA MÉDICO", "Eu tenho consulta médica.")]
    [InlineData("EU CASA PERTO", "Eu moro perto.")]
    [InlineData("PARECER FELIZ ELE", "Ele parece feliz.")]
    public void Compose_WithoutAVerb_ShouldSayTheOneThatIsMissing(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    /// <summary>The same sign is the house, being at home and living somewhere.</summary>
    [Theory]
    [InlineData("EU CASA", "Eu estou em casa.")]
    [InlineData("EU CASA AQUI", "Eu moro aqui.")]
    [InlineData("EU CASA SOZINHO", "Eu moro sozinho.")]
    [InlineData("EU CASA AQUI SOZINHO", "Eu moro aqui sozinho.")]
    [InlineData("EU CASA COM MEU MÃE", "Eu moro com minha mãe.")]
    [InlineData("MEU FILHO CASA COMIGO", "Meu filho mora comigo.")]
    [InlineData("NÓS CASA JUNTO", "Nós moramos juntos.")]
    [InlineData("QUERER CASA JUNTO MEU ESPOSA", "Quero morar junto com minha esposa.")]
    [InlineData("EU QUERER CASA GRANDE", "Eu quero casa grande.")]
    [InlineData("EU IR CASA SOZINHO", "Eu vou para casa sozinho.")]
    [InlineData("EU NÃO CASA AQUI", "Eu não moro aqui.")]
    [InlineData("EU CASA NESTA BAIRRO", "Eu moro neste bairro.")]
    [InlineData("EU CASA EXTERIOR", "Eu moro no exterior.")]
    [InlineData("NÓS CASA TERCEIRO ANDAR&PRÉDIO", "Nós moramos no terceiro andar.")]
    [InlineData("SALVADOR&CIDADE EU CASA", "Eu moro em Salvador.")]
    [InlineData("VOCÊ CASA QUEM", "Com quem você mora?")]
    [InlineData("QUEM CASA AQUI", "Quem mora aqui?")]
    [InlineData("MEU CASA LONGE", "Minha casa fica longe.")]
    public void Compose_SignForTheHouse_ShouldSayWhoLivesThere(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("VOCÊ FALAR COM QUEM", "Com quem você fala?")]
    [InlineData("COM QUEM VOCÊ FALAR", "Com quem você fala?")]
    [InlineData("VOCÊ CASA COM QUEM", "Com quem você mora?")]
    [InlineData("EU ENTREGAR DOCUMENTO PARA QUEM", "Para quem eu entrego documento?")]
    [InlineData("VOCÊ IR PARA ONDE", "Para onde você vai?")]
    [InlineData("VOCÊ DOR DESDE QUANDO", "Desde quando você está com dor?")]
    [InlineData("ESSE REMÉDIO PARA QUE", "Para que é esse remédio?")]
    [InlineData("ELE FALAR SOBRE QUE", "Sobre o que ele fala?")]
    [InlineData("EU QUERER COMUNICADO ASSUNTO COMO PAGAR", "Eu quero informação sobre como pagar.")]
    public void Compose_PrepositionBeforeTheQuestionWord_ShouldStayWithIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    [Theory]
    [InlineData("*Tom 2S_AJUDAR_1S", "Tom me ajuda.")]
    [InlineData("MEU TIO 2S_DAR_1S PRESENTE", "Meu tio me dá presente.")]
    [InlineData("MEU LIVRO 2S_DAR_1S", "Você me dá meu livro.")]
    [InlineData("MÉDICO 1S_AJUDAR_2S", "O médico ajuda você.")]
    [InlineData("EU 1S_VER_2S MOSCA", "Eu vejo mosca.")]
    [InlineData("VOCÊ JÁ 1S_VER_2S MOSCA", "Você já viu mosca.")]
    [InlineData("1S_PERGUNTAR_2S *Tom", "Eu pergunto a Tom.")]
    [InlineData("1S_AJUDAR_2S AGORA", "Eu ajudo você agora.")]
    [InlineData("COM MÉDICO EU FALAR", "Eu falo com o médico.")]
    public void Compose_VerbThatMovesAndSomebodyWhoWasSigned_ShouldTellWhoDoesIt(string signs, string expected) =>
        ComposeFromTheList(signs).Should().Be(expected);

    /// <summary>An entry of two words that is cut at the end of a line becomes two wrong entries.</summary>
    [Fact]
    public void WordFile_EntriesOfManyWords_ShouldNotBeCutBetweenLines()
    {
        string[] lines = File.ReadAllLines(SignTexts.Find("src", "SignBridge.Nlp", "portuguese-words.txt"));
        static bool HasWords(string line) => line.Length > 0 && line[0] is not ('[' or '#');

        lines.Where((line, i) => HasWords(line) && !line.EndsWith(',') && i + 1 < lines.Length && HasWords(lines[i + 1]))
            .Should().BeEmpty();
    }

    /// <summary>With the texts that the list of the site gives to the signs.</summary>
    private static string ComposeFromTheList(string signs) => LibrasSentenceComposer.Compose(
        [.. signs.Split(' ').Select(static gloss => gloss[0] == '*'
            ? new LibrasWord(string.Join('-', gloss[1..].ToUpperInvariant().ToCharArray()), gloss[1..], Spelled: true)
            : new LibrasWord(gloss, SignTexts.Portuguese[gloss]))]);

    private static string Compose(string signs) => LibrasSentenceComposer.Compose(
        [.. signs.Split(' ').Select(static gloss => gloss[0] == '*'
            ? new LibrasWord(string.Join('-', gloss[1..].ToUpperInvariant().ToCharArray()), gloss[1..], Spelled: true)
            : new LibrasWord(
                gloss.ToUpperInvariant(),
                gloss.Any(char.IsLower) ? gloss : gloss.Replace('_', ' ').ToLowerInvariant()))]);
}
