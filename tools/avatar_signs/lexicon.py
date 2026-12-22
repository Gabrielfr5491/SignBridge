"""Escolhe os sinais e monta a tabela de formas do português para sinais do dicionário."""

from __future__ import annotations

import re
import unicodedata

import simplemma
from wordfreq import top_n_list

# Os 40 conceitos do SignBridge e o sinal do dicionário que mostra cada um.
CONCEPTS = {
    "GREETING_HELLO": "OLÁ", "COURTESY_THANK_YOU": "OBRIGADO", "COURTESY_PLEASE": "POR_FAVOR",
    "COURTESY_SORRY": "DESCULPA", "RESPONSE_YES": "SIM", "RESPONSE_NO": "NÃO", "PRONOUN_I": "EU",
    "PRONOUN_YOU": "VOCÊ", "VERB_WANT": "QUERER", "NOUN_WATER": "ÁGUA", "VERB_NEED": "PRECISAR",
    "VERB_UNDERSTAND": "ENTENDER", "VERB_WAIT": "ESPERAR", "VERB_HELP": "AJUDAR", "VERB_GIVE": "DAR",
    "VERB_ASK": "PERGUNTAR", "VERB_TELL": "AVISAR", "SYMPTOM_PAIN": "DOR", "NOUN_HEAD": "CABEÇA",
    "NOUN_CHEST": "PEITO", "NOUN_STOMACH": "BARRIGA", "NOUN_DOCTOR": "MÉDICO",
    "NOUN_HOSPITAL": "HOSPITAL", "NOUN_MEDICINE": "REMÉDIO", "URGENCY_EMERGENCY": "EMERGÊNCIA",
    "STATUS_BETTER": "MELHOR", "STATUS_WORSE": "PIOR", "NOUN_BATHROOM": "BANHEIRO",
    "NOUN_FEAR": "MEDO", "ADJ_BAD": "RUIM", "NOUN_VACCINE": "VACINA", "NOUN_WILL": "VONTADE",
    "NOUN_STUDENT": "ALUNO", "VERB_KNOW": "CONHECER", "NOUN_APPLE": "MAÇÃ", "NUM_FIVE": "5",
    "NOUN_NOISE": "BARULHO", "NOUN_HOME": "CASA", "NOUN_FAMILY": "FAMÍLIA", "NOUN_WORK": "TRABALHAR",
}
DIRECTIONS = {
    "VERB_HELP": "AJUDAR", "VERB_GIVE": "DAR", "VERB_ASK": "PERGUNTAR", "VERB_TELL": "AVISAR",
}
# Palavras que o dicionário só traz separadas por sentido: o sentido mais comum na conversa.
SENSES = {
    "ACABAR": "ACABAR&TERMINAR", "LIGAÇÃO": "LIGAÇÃO&TELEFONE", "RECEITA": "RECEITA&MÉDICA",
    "PÔR": "PÔR&COLOCAR", "CONSELHO": "CONSELHO&ACONSELHAR", "LEVE": "LEVE&POUCO&PESO",
    "MENOR": "MENOR&TAMANHO", "SAÍDA": "SAÍDA&PORTA", "RENDA": "RENDA&DINHEIRO",
    "INDICAR": "INDICAR&MOSTRAR", "PEDIDO": "PEDIDO&PEDIR", "FUNDO": "FUNDO&PROFUNDO",
    "PESSOAL": "PESSOAL&PARTICULAR", "PARTIDA": "PARTIDA&JOGO", "APARELHO": "APARELHO&INSTRUMENTO",
}
# Lematizações erradas do simplemma entre as palavras frequentes ("" = não sinalizar).
FIXES = {
    "SUAS": "SEU", "SUA": "SEU", "MINHAS": "MEU", "MINHA": "MEU", "MEUS": "MEU", "SEUS": "SEU",
    "MELHORES": "MELHOR", "PIORES": "PIOR", "AMIGAS": "AMIGO", "GAMES": "JOGO", "GAME": "JOGO",
    "POLICIA": "POLÍCIA", "VIMOS": "VER", "VIRAM": "VER", "VENDO": "VER", "IRMÃS": "IRMÃ",
    "MENINAS": "MENINA", "SENTEM": "SENTIR", "MINISTRA": "MINISTRO", "SUJA": "SUJO",
    "UNHAS": "UNHA", "CURTAS": "CURTO", "PROFESSORA": "PROFESSOR", "PROFESSORAS": "PROFESSOR",
    "CORES": "COR", "FILHAS": "FILHA", "GAROTAS": "GAROTA", "COMENDO": "COMER", "FALO": "FALAR",
    "AMO": "AMAR", "VALEU": "OBRIGADO", "ACABOU": "ACABAR", "MORTO": "MORRER", "MORTA": "MORRER",
    "DESTES": "", "MEDIA": "", "PAPA": "", "QUADRINHOS": "", "SOARES": "", "MAIA": "",
    "FERREIRA": "", "FI": "", "RUI": "", "SARA": "", "NINA": "", "CUNHA": "", "SOME": "",
    "MARQUES": "", "MARCOS": "", "SOS": "SOCORRO", "ÀS": "", "HOW": "",
    # A Libras não conjuga: sem isto, "preciso" viraria o adjetivo "exato" e "gosto", o paladar.
    "QUER": "QUERER", "PRECISO": "PRECISAR", "PRECISA": "PRECISAR", "GOSTO": "GOSTAR", "GOSTA": "GOSTAR",
    "GOSTOU": "GOSTAR", "ACHO": "ACHAR", "FALA": "FALAR", "CONSIGO": "CONSEGUIR", "CONSEGUIDO": "CONSEGUIR",
    "TRAZ": "TRAZER", "TIVERAM": "TER", "TIVER": "TER", "ESPERANDO": "ESPERAR", "ACONTECENDO": "ACONTECER",
    "PEÇA": "PEDIR", "MATA": "MATAR", "AMA": "AMAR", "VENHA": "VIR", "VINHA": "VIR", "COMPRA": "COMPRAR",
    "DEPENDE": "DEPENDER", "MANTÉM": "MANTER", "CONTÉM": "CONTER", "DESEJA": "DESEJAR", "MUDA": "MUDAR",
    "CRIA": "CRIAR", "TOCA": "TOCAR", "LAVA": "LAVAR", "COBRE": "COBRIR", "COMA": "COMER", "ACESSE": "ACESSAR",
    "ACOMPANHANDO": "ACOMPANHAR", "LIGA": "LIGAR", "LANÇA": "LANÇAR", "LIMPA": "LIMPAR", "JUNTA": "JUNTAR",
    "VAI": "IR", "FOI": "IR", "FUI": "IR", "FORAM": "IR", "FOMOS": "IR", "FORA": "", "TI": "", "NUM": "", "ATE": "ATÉ", "CIA": "",
}
# Expressões que não têm verbete próprio, ou cujo verbete a regra geral abaixo descartaria.
PHRASES = {
    "O QUE": "O_QUE", "DE NOVO": "DE_NOVO", "DE NADA": "DE_NADA", "COM LICENCA": "COM_LICENÇA",
    "TUDO BOM": "TUDO_BEM", "COMO VAI": "TUDO_BEM", "ATE LOGO": "TCHAU", "POR GENTILEZA": "POR_FAVOR",
    "MUITO OBRIGADO": "OBRIGADO", "MUITO OBRIGADA": "OBRIGADA", "DESCULPA AI": "DESCULPA",
    "PASSAR MAL": "MAL", "PASSANDO MAL": "MAL", "PASSEI MAL": "MAL", "PASSOU MAL": "MAL",
    "PONTO DE ONIBUS": "PONTO&ÔNIBUS", "SAO PAULO": "SÃO_PAULO", "RIO DE JANEIRO": "RIO_DE_JANEIRO",
}
# Artigos, preposições e verbos de ligação: a Libras não os sinaliza.
SKIPPED_LEMMAS = {"SER", "ESTAR", "HAVER", "O", "A", "UM", "DE", "EM", "AO", "DO", "FICAR", "E", "É"}
# Sentidos oferecidos pelo site quando a palavra é ambígua (AmbiguityRules no C#).
CHOICES = ("BANCO&DINHEIRO", "BANCO&SENTAR", "MANGA&FRUTA", "MANGA&ROUPA", "PONTO&ÔNIBUS", "PONTO&AVALIAÇÃO")
# Fora das palavras mais frequentes, mas comuns em consulta, balcão e conversa do dia a dia.
EVERYDAY = """
ALERGIA ALÉRGICO TOSSE TOSSIR TONTURA TONTO ENJOO VÔMITO VOMITAR NÁUSEA DIARREIA GRIPE RESFRIADO
ENXAQUECA FEBRE COCEIRA INCHADO INFECÇÃO INFLAMAÇÃO CURATIVO SERINGA INJEÇÃO COMPRIMIDO XAROPE
POMADA ENFERMEIRO ENFERMEIRA DENTISTA PSICÓLOGO FARMÁCIA AMBULÂNCIA CONSULTA EXAME CIRURGIA GRÁVIDA
GRAVIDEZ DIABETES PRESSÃO ASMA PULMÃO RIM FÍGADO GARGANTA PESCOÇO JOELHO TORNOZELO COTOVELO OMBRO
COSTAS BARRIGA UMBIGO TESTA QUEIXO ORELHA NARIZ CPF RG CARTEIRA SENHA FILA GUICHÊ RECEPÇÃO
RECEPCIONISTA ATENDENTE INTÉRPRETE SURDO OUVINTE LIBRAS CADEIRANTE ELEVADOR ESCADA CORREDOR
BEBEDOURO ALMOÇO JANTAR LANCHE CAFÉ PÃO LEITE ARROZ FEIJÃO CARNE FRANGO QUEIJO SALADA SUCO
REFRIGERANTE CERVEJA BANANA LARANJA MAÇÃ UVA ABACAXI MELANCIA MORANGO TOMATE BATATA CEBOLA ALHO SAL
AÇÚCAR ÓLEO MANTEIGA BOLO CHOCOLATE SORVETE PIZZA GARFO FACA COLHER COPO PRATO GUARDANAPO GELADEIRA
FOGÃO COZINHA QUARTO SALA BANHO CHUVEIRO SABONETE TOALHA ESCOVA CAMISA CALÇA SAPATO MEIA VESTIDO
CASACO ÓCULOS RELÓGIO CHAVE CELULAR COMPUTADOR INTERNET AVÔ AVÓ TIO TIA PRIMO PRIMA SOBRINHO
SOBRINHA NETO NETA SOGRA SOGRO CUNHADO CUNHADA NAMORADO NAMORADA MARIDO ESPOSA BEBÊ VIZINHO
SEGUNDA TERÇA QUARTA QUINTA SEXTA SÁBADO DOMINGO JANEIRO FEVEREIRO MARÇO ABRIL MAIO JUNHO JULHO
AGOSTO SETEMBRO OUTUBRO NOVEMBRO DEZEMBRO ONTEM HOJE AMANHÃ CEDO TARDE MADRUGADA CANSADO TRISTE
FELIZ BRAVO CALMO NERVOSO ANSIOSO PREOCUPADO ASSUSTADO CONFUSO SAUDADE VERGONHA CIÚME ORGULHO
PROFESSOR DIRETOR SECRETARIA MATRÍCULA PROVA LIÇÃO CADERNO CANETA LÁPIS BORRACHA MOCHILA
""".split()
FREQUENT_WORDS = 6000
MAX_FORMS = 40000


def fold(text: str) -> str:
    return "".join(c for c in unicodedata.normalize("NFD", text) if unicodedata.category(c) != "Mn")


def prefer_infinitives(forms: dict[str, str], movements: dict) -> dict[str, str]:
    """Troca formas conjugadas pelo infinitivo quando o dicionário mostra o mesmo movimento nas duas."""

    def base(sign: str) -> str:
        lemma = simplemma.lemmatize(sign.lower(), lang="pt").upper()
        same = lemma in movements and movements[lemma] == movements[sign]
        return lemma if same and re.fullmatch(r".+[AEIOÔ]R", lemma) else sign

    return {word: base(sign) for word, sign in forms.items()}


def build(manifest: dict) -> tuple[set[str], dict[str, str], dict[str, str]]:
    """Devolve (sinais a exportar, forma -> sinal, expressão -> sinal)."""
    plain = {k for k in manifest if re.fullmatch(r"[A-ZÀ-Ü]{2,}", k)}

    def sign_of(lemma: str) -> str | None:
        if lemma in plain:
            return lemma
        sense = SENSES.get(lemma)
        return sense if sense in manifest else None

    words = [w.upper() for w in top_n_list("pt", 60000) if re.fullmatch(r"[a-zà-ü]{2,}", w)]
    rank = {w: i for i, w in enumerate(words)}
    forms: dict[str, str] = {}
    for position, word in enumerate(words[:MAX_FORMS]):
        lemma = simplemma.lemmatize(word.lower(), lang="pt").upper()
        if word in FIXES:
            sign = sign_of(FIXES[word]) if FIXES[word] else None
        elif lemma in SKIPPED_LEMMAS or word in SKIPPED_LEMMAS:
            sign = None
        else:
            sign = sign_of(word) or sign_of(lemma)
        if sign:
            forms[word] = sign

    signs = set(CONCEPTS.values()) | {s for w, s in forms.items() if rank[w] < FREQUENT_WORDS}
    for word in EVERYDAY:
        sign = sign_of(word) or next((k for k in manifest if k.startswith(word + "&")), None)
        if sign:
            signs.add(sign)
            forms.setdefault(word, sign)
    signs |= set(CHOICES)
    forms = {w: s for w, s in forms.items() if s in signs}
    # Quem digita sem acento recebe a palavra acentuada mais frequente.
    for word in list(forms):
        forms.setdefault(fold(word), forms[word])

    phrases: dict[str, str] = {}
    for name in manifest:
        parts = name.split("_")
        if not 2 <= len(parts) <= 4 or not all(re.fullmatch(r"[A-ZÀ-Ü]+", x) for x in parts):
            continue
        if parts[0] in {"NÃO", "NAO", "A", "E", "O", "EM", "DE", "QUE", "COM", "PARA", "SE", "EX"}:
            continue
        if parts[-1] in {"SIM", "EXPRESSÃO"} or any(rank.get(x, 99999) > 4000 and x not in {"A", "E", "O"} for x in parts):
            continue
        phrases[fold(" ".join(parts))] = name
    phrases |= PHRASES
    signs |= set(phrases.values())

    signs |= {chr(c) for c in range(65, 91)} | set("0123456789")
    for verb in DIRECTIONS.values():
        signs |= {f"1S_{verb}_2S", f"2S_{verb}_1S"}
    return signs & set(manifest), forms, phrases
