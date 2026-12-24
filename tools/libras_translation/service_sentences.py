"""Sentences of the counter, the clinic, the bank and the school, to train the translation on what customer service says.

VLibrasBD is mostly government text: it has "agendamento", and hardly ever "sente aqui" or "débito ou crédito?". Each line of
`service_sentences.txt` holds several ways of saying one thing in Portuguese and its signs, in the order and with the names
VLibrasBD uses, after a "|". `{o:local}` is a place with its article, `{local}` the place alone, and the signs take the same
one. A slot of the signs that the Portuguese did not use is left out. No Libras speaker has reviewed them.
"""

from __future__ import annotations

import random
import re
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path

from text_tokens import MONTHS

HERE = Path(__file__).resolve().parent
SLOT = re.compile(r"\{(?:(\w+):)?(\w+)\}")
CONTRACTIONS = {
    "o": "o a os as", "em": "no na nos nas", "a": "ao à aos às", "de": "do da dos das", "do": "do da dos das",
    "um": "um uma uns umas", "de_um": "de um|de uma|de uns|de umas", "seu": "seu sua seus suas",
}  # fmt: skip
ARTICLES = ("o", "a", "os", "as")

WORDS = {
    "local": """
        o banheiro=BANHEIRO; o banheiro=BANHEIRO; a recepção=RECEPÇÃO; o caixa=CAIXA; a farmácia=FARMÁCIA;
        o laboratório=LABORATÓRIO; a secretaria=SECRETARIA; o elevador=ELEVADOR; a escada=ESCADA; a saída=SAÍDA&PORTA;
        a entrada=ENTRADA&PORTA; o estacionamento=ESTACIONAMENTO; o balcão=BALCÃO; o hospital=HOSPITAL; o banco=BANCO;
        a loja=LOJA; o ponto de ônibus=PONTO&ÔNIBUS; a biblioteca=BIBLIOTECA; o restaurante=RESTAURANTE;
        a sala de espera=SALA&ESPERA; o cartório=CARTÓRIO; a cozinha=COZINHA; o refeitório=REFEITÓRIO; a cantina=CANTINA;
        a escola=ESCOLA; a rodoviária=RODOVIÁRIA; o posto de saúde=POSTO SAÚDE; a delegacia=DELEGACIA;
        a prefeitura=PREFEITURA; o auditório=AUDITÓRIO; a emergência=EMERGÊNCIA; o mercado=MERCADO; a sala=SALA;
        o provador=LUGAR EXPERIMENTAR&ROUPA""",
    "doc": """
        o documento=DOCUMENTO&IDENTIDADE; o documento=DOCUMENTO&IDENTIDADE; a identidade=IDENTIDADE&DOCUMENTO;
        a identidade=IDENTIDADE&DOCUMENTO; o RG=RG; o CPF=CPF; a carteira de motorista=CARTEIRA&MOTORISTA;
        o cartão do SUS=CARTÃO SUS; o passaporte=PASSAPORTE; a certidão de nascimento=CERTIDÃO NASCIMENTO;
        o comprovante de residência=COMPROVANTE RESIDÊNCIA; o comprovante de endereço=COMPROVANTE ENDEREÇO;
        o título de eleitor=TÍTULO&ELEITOR; a certidão de casamento=CERTIDÃO CASAMENTO; o cartão=CARTÃO;
        a carteirinha=CARTEIRINHA; a receita=RECEITA&MÉDICA; o exame=EXAME; o comprovante=COMPROVANTE;
        o protocolo=PROTOCOLO; o contrato=CONTRATO; a foto=FOTO""",
    "prof": """
        o médico=MÉDICO; o médico=MÉDICO; a médica=MÉDICO; o doutor=DOUTOR; a doutora=DOUTOR; o enfermeiro=ENFERMEIRO;
        a enfermeira=ENFERMEIRO; o dentista=DENTISTA; a dentista=DENTISTA; o gerente=GERENTE; o gerente=GERENTE;
        a gerente=GERENTE; o professor=PROFESSOR; a professora=PROFESSOR; o diretor=DIRETOR; a diretora=DIRETOR;
        o atendente=ATENDENTE; a atendente=ATENDENTE; a secretária=SECRETÁRIO; o psicólogo=PSICÓLOGO;
        a psicóloga=PSICÓLOGO; o advogado=ADVOGADO; o coordenador=COORDENADOR; a coordenadora=COORDENADOR;
        o segurança=SEGURANÇA; o intérprete=INTÉRPRETE; a intérprete=INTÉRPRETE; o vendedor=VENDEDOR;
        o responsável=RESPONSÁVEL; o supervisor=SUPERVISOR; o farmacêutico=FARMACÊUTICO; o chefe=CHEFE""",
    "prod": """
        o leite=LEITE; o pão=PÃO; o café=CAFÉ; o arroz=ARROZ; o feijão=FEIJÃO; a carne=CARNE; o açúcar=AÇÚCAR;
        o celular=CELULAR; o sapato=SAPATO; a camisa=CAMISA; a calça=CALÇAS; o vestido=VESTIDO; o remédio=REMÉDIO;
        o remédio=REMÉDIO; o livro=LIVRO; a mesa=MESA; a cadeira=CADEIRA; a bolsa=BOLSA; o queijo=QUEIJO; o frango=FRANGO;
        a fruta=FRUTA; a água=ÁGUA; o suco=SUCO; o chocolate=CHOCOLATE; o computador=COMPUTADOR; a televisão=TELEVISÃO;
        a geladeira=GELADEIRA; o fogão=FOGÃO; o sabonete=SABONETE; o papel=PAPEL; a caneta=CANETA; o relógio=RELÓGIO;
        o bolo=BOLO; a pizza=PIZZA; o sorvete=SORVETE; o peixe=PEIXE; o ovo=OVO; o óculos=ÓCULOS; a cama=CAMA;
        o caderno=CADERNO; o produto=PRODUTO; o produto=PRODUTO; a máquina=MÁQUINA; o carro=CARRO; o ingresso=INGRESSO""",
    "roupa": """
        a camisa=CAMISA; a camiseta=CAMISETA; a calça=CALÇAS; a blusa=BLUSA; a blusa=BLUSA; o vestido=VESTIDO; a saia=SAIA;
        o casaco=CASACO; a jaqueta=JAQUETA; o sapato=SAPATO; o tênis=TÊNIS; a bermuda=BERMUDA; a meia=MEIA;
        o chapéu=CHAPÉU; a roupa=ROUPA""",
    "bebida": """
        a água=ÁGUA; o café=CAFÉ; o suco=SUCO; o refrigerante=REFRIGERANTE; o leite=LEITE; o chá=CHÁ; a cerveja=CERVEJA;
        o vinho=VINHO""",
    "meio": """
        o cartão=CARTÃO; o dinheiro=DINHEIRO; o Pix=PIX; o Pix=PIX; o cheque=CHEQUE; o cartão de crédito=CARTÃO_DE_CRÉDITO;
        o cartão de débito=CARTÃO DÉBITO; o boleto=BOLETO; a transferência=TRANSFERÊNCIA; o débito=DÉBITO;
        o crédito=CRÉDITO""",
    "parte": """
        a cabeça=CABEÇA; a barriga=BARRIGA; a garganta=GARGANTA; o dente=DENTE; as costas=COSTAS; a perna=PERNA;
        o braço=BRAÇO; o ouvido=OUVIDO; o peito=PEITO; o joelho=JOELHO; o pé=PÉ; a mão=MÃO; o olho=OLHO;
        o estômago=ESTÔMAGO; a coluna=COLUNA; o pescoço=PESCOÇO; o ombro=OMBRO""",
    "sint": """
        febre=FEBRE; febre=FEBRE; tosse=TOSSE; tontura=TONTURA; dor de cabeça=DOER CABEÇA; dor de garganta=DOER GARGANTA;
        dor de barriga=DOER BARRIGA; vômito=VÔMITO; diarreia=DIARREIA; falta de ar=FALTAR&AR; diabetes=DIABETES;
        gripe=GRIPE; enjoo=ENJOO; alergia=ALERGIA; dengue=DENGUE; frio=FRIO; sangramento=SANGRAMENTO; infecção=INFECÇÃO""",
    "lugar": """
        a loja=LOJA; a loja=LOJA; o banco=BANCO; a farmácia=FARMÁCIA; a secretaria=SECRETARIA; o posto de saúde=POSTO SAÚDE;
        o restaurante=RESTAURANTE; a escola=ESCOLA; o mercado=MERCADO; o supermercado=SUPERMERCADO; a clínica=CLÍNICA;
        o hospital=HOSPITAL; a biblioteca=BIBLIOTECA; o cartório=CARTÓRIO; a padaria=PADARIA; o laboratório=LABORATÓRIO;
        a prefeitura=PREFEITURA; o cinema=CINEMA; o museu=MUSEU; o shopping=SHOPPING; o correio=CORREIO;
        a recepção=RECEPÇÃO""",
    "dado": """
        o CPF=CPF; o CPF=CPF; o RG=RG; o telefone=TELEFONE; o telefone=TELEFONE; o número de telefone=NÚMERO TELEFONE;
        o celular=CELULAR; o endereço=ENDEREÇO; o e-mail=E_MAIL; o email=E_MAIL; o CEP=CEP; o CNPJ=CNPJ;
        o número do SUS=NÚMERO SUS""",
    "cor": """
        azul=AZUL; preto=PRETO; preta=PRETO; branco=BRANCO; branca=BRANCO; vermelho=VERMELHO; vermelha=VERMELHO;
        verde=VERDE; amarelo=AMARELO; amarela=AMARELO; rosa=ROSA&COR; cinza=CINZA&COR; marrom=MARROM; roxo=ROXO;
        laranja=LARANJA&COR""",
    "ord": """
        primeiro=PRIMEIRO&ORDINAL; segundo=SEGUNDO&ORDINAL; terceiro=TERCEIRO&ORDINAL; quarto=QUARTO&ORDINAL;
        quinto=QUINTO&ORDINAL; último=ÚLTIMO""",
    "semana": """
        segunda-feira=SEGUNDA_FEIRA; terça-feira=TERÇA_FEIRA; quarta-feira=QUARTA_FEIRA; quinta-feira=QUINTA_FEIRA;
        sexta-feira=SEXTA_FEIRA; sábado=SÁBADO; domingo=DOMINGO; segunda=SEGUNDA_FEIRA; terça=TERÇA_FEIRA;
        sexta=SEXTA_FEIRA""",
    "v": """
        entrar=ENTRAR; sair=SAIR; esperar=ESPERAR; sentar=SENTAR; fumar=FUMAR; comer=COMER; beber=BEBER;
        estacionar=ESTACIONAR; tirar foto=FOTOGRAFAR; pagar=PAGAR; assinar=ASSINAR; voltar=VOLTAR; levar=LEVAR;
        comprar=COMPRAR; trocar=TROCAR; ligar=TELEFONAR; dormir=DORMIR; descansar=DESCANSAR; deitar=DEITAR;
        trabalhar=TRABALHAR; estudar=ESTUDAR; conversar=CONVERSAR; usar o celular=USAR CELULAR;
        fazer o cadastro=FAZER CADASTRO; fazer exame=FAZER EXAME; ir ao médico=IR MÉDICO; ir ao banheiro=IR BANHEIRO;
        escolher=ESCOLHER; cancelar=CANCELAR; marcar horário=AGENDAR HORÁRIO; ajudar=AJUDAR; falar=FALAR;
        perguntar=PERGUNTAR; ir embora=EMBORA&SAIR; esperar aqui=ESPERAR AQUI; voltar amanhã=VOLTAR AMANHÃ;
        pagar agora=PAGAR AGORA; tomar banho=BANHO; correr=CORRER; dirigir=DIRIGIR; escrever=ESCREVER; ler=LER;
        aprender Libras=APRENDER LIBRAS; fazer matrícula=FAZER MATRÍCULA; fazer cirurgia=FAZER CIRURGIA;
        ficar aqui=FICAR&PERMANECER AQUI; trazer documento=TRAZER DOCUMENTO&IDENTIDADE; tomar remédio=TOMAR REMÉDIO;
        tomar vacina=VACINAR; abrir=ABRIR&PORTA; fechar=FECHAR&PORTA; chegar cedo=CHEGAR CEDO; participar=PARTICIPAR""",
}


@dataclass(frozen=True)
class Word:
    article: str
    text: str
    signs: str

    def after(self, preposition: str) -> str:
        forms = CONTRACTIONS[preposition]
        forms = forms.split("|") if "|" in forms else forms.split()
        return f"{forms[ARTICLES.index(self.article)]} {self.text}"


def _spelled(text: str) -> Word:
    return Word("", text, text.upper())


def _words(entries: str) -> list[Word]:
    out = []
    for entry in entries.split(";"):
        text, signs = entry.strip().split("=")
        article, _, noun = text.partition(" ")
        out.append(Word(article, noun, signs) if noun and article in ARTICLES else Word("", text, signs))
    return out


SLOTS = {name: _words(entries) for name, entries in WORDS.items()}


def _number(rng: random.Random) -> str:
    return str(rng.choice([rng.randint(2, 10), rng.randint(2, 10), rng.randint(2, 60)]))


def _day(rng: random.Random) -> Word:
    kind = rng.random()
    if kind < 0.12:
        return Word("", "hoje", "HOJE")
    if kind < 0.34:
        return Word("", "amanhã", "AMANHÃ")
    if kind < 0.39:
        return Word("", "depois de amanhã", "DEPOIS AMANHÃ")
    if kind < 0.78:
        day = rng.choice(SLOTS["semana"])
        return Word("", ("no " if day.text in {"sábado", "domingo"} else "na ") + day.text, day.signs)
    if kind < 0.85:
        return Word("", "semana que vem", "PRÓXIMO SEMANA")
    number = rng.randint(1, 31)
    if kind < 0.93:
        return Word("", f"dia {number}", f"DIA {number}")
    month = rng.choice(MONTHS)
    return Word("", f"dia {number} de {month}", f"DIA {number} {month.upper()}")


def _price(rng: random.Random) -> Word:
    round_price = rng.choice([10, 20, 50, 100, 200, 500, 1000, 1500])
    reais = rng.choice([rng.randint(2, 99), rng.randint(2, 99), rng.randint(100, 999), round_price])
    if rng.random() < 0.6:
        return Word("", f"{reais} reais", f"{reais} REAL&MOEDA")
    cents = rng.choice([50, 50, 90, 99, 25, 75, rng.randint(1, 99)])
    return Word("", f"{reais} reais e {cents} centavos", f"{reais} REAL&MOEDA {cents} CENTAVO")


def templates(path: Path = HERE / "service_sentences.txt") -> list[tuple[list[str], str]]:
    out = []
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.strip():
            ways, signs = line.rsplit("|", 1)
            out.append(([way.strip() for way in ways.split(" / ")], signs.strip()))
    return out


def fill(way: str, signs: str, rng: random.Random, names: list[str]) -> tuple[str, str]:
    """One sentence of a template and its signs. A name in the signs is the Portuguese word in capitals: it is spelled."""
    used: dict[str, Word] = {}
    makers: dict[str, Callable[[], Word]] = {
        "nome": lambda: _spelled(rng.choice(names)),
        "n": lambda: _spelled(_number(rng)),
        "m": lambda: _spelled(str(rng.randint(int(used["h"].text) + 1, 24))),
        "h": lambda: _spelled(str(rng.randint(6, 22))),
        "dia": lambda: _day(rng),
        "preco": lambda: _price(rng),
    }

    def word(slot: str) -> Word:
        if slot not in used:
            kind = slot.rstrip("2")
            taken = {other.signs for other in used.values()}
            used[slot] = makers[kind]() if kind in makers else rng.choice([w for w in SLOTS[kind] if w.signs not in taken])
        return used[slot]

    if "{dado}" in way and "{n}" in way:
        used["n"] = _spelled(str(rng.randint(1, 9)) + "".join(rng.choices("0123456789", k=rng.choice([7, 8, 10, 10]))))
    text = SLOT.sub(lambda slot: word(slot[2]).after(slot[1]) if slot[1] else word(slot[2]).text, way)
    if "{h} horas" in way and rng.random() < 0.25:
        minutes = str(rng.choice([15, 30, 30, 30, 45, 10, 20, 40, 50]))
        text = text.replace(f"{used['h'].text} horas", f"{used['h'].text} horas {minutes} minutos", 1)
        signs = signs.replace("{h} HORA", f"{{h}} HORA {minutes} MINUTO", 1)
    signs = SLOT.sub(lambda slot: _agree(signs, slot, used), signs)
    text = re.sub(r"\bpara (na|no) ", "para ", text)
    return text[0].upper() + text[1:], re.sub(r"\bSEU (?=♀)", "SUA ", " ".join(signs.split())).replace("♀", "")


def _agree(signs: str, slot: re.Match, used: dict[str, Word]) -> str:
    word = used.get(slot[2])
    if word is None:
        return ""
    return ("♀" if word.article in {"a", "as"} else "") + word.signs


def sentences(seed: int, names: list[str], each: int = 6) -> list[tuple[str, str]]:
    """Every way of every template, `each` times with other words when it has slots."""
    rng = random.Random(seed)
    out: dict[str, str] = {}
    for ways, signs in templates():
        for way in ways:
            slots = len(set(SLOT.findall(way)))
            for _ in range(1 if not slots else each if slots == 1 else each + 3):
                text, glosses = fill(way, signs, rng, names)
                out.setdefault(text, glosses)
    return list(out.items())
