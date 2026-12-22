"""Sentences of LIBRAS-EQT-UECE (CC BY-NC 4.0, doi:10.5281/zenodo.21398895) as training targets.

The corpus publishes one Portuguese sentence per recording and leaves its gloss field empty. The
tokens below are therefore PSEUDO-GLOSSES: content words of the Portuguese sentence, in Portuguese
order. They are a training target, not a linguistic annotation of what was signed.
"""

from __future__ import annotations

import re
import unicodedata

DROPPED = frozenset(
    "a o as os um uma de da do das dos em na no nas nos para pelo pela por com que e ou eu meu minha "
    "minhas sobre esta estou esta e ha este existem via forma".split()
)
LEMMAS = {
    "quero": "QUERER", "desejo": "QUERER", "consultar": "CONSULTAR", "historico": "HISTORICO",
    "faturamento": "FATURA", "fatura": "FATURA", "faturas": "FATURA", "conta": "CONTA", "contas": "CONTA",
    "pagar": "PAGAR", "paguei": "PAGAR", "pago": "PAGAR", "paga": "PAGAR", "pagamento": "PAGAR",
    "informacoes": "INFORMAR", "informar": "INFORMAR", "todas": "TODO", "toda": "TODO", "tudo": "TODO",
    "aberto": "ABERTO", "abertas": "ABERTO", "outras": "OUTRO", "outros": "OUTRO", "outro": "OUTRO",
    "servicos": "SERVICO", "servico": "SERVICO", "alguns": "ALGUNS", "comodos": "COMODO", "comodo": "COMODO",
    "oscilando": "OSCILAR", "oscilou": "OSCILAR", "oscilar": "OSCILAR", "caiu": "CAIR", "cair": "CAIR",
    "faltou": "FALTAR", "faltando": "FALTAR", "falta": "FALTAR", "faltar": "FALTAR",
    "religar": "RELIGAR", "religacao": "RELIGAR", "liguem": "RELIGAR", "ligada": "RELIGAR",
    "cadastar": "CADASTRAR", "cadastrar": "CADASTRAR", "email": "EMAIL", "confirmo": "CONFIRMAR",
    "voltar": "VOLTAR", "volta": "VOLTAR", "urgencia": "URGENTE", "existem": "HAVER", "tem": "HAVER",
    "enviar": "ENVIAR", "receber": "RECEBER", "modificar": "ALTERAR", "mudar": "ALTERAR",
    "alterar": "ALTERAR", "atualizar": "ALTERAR", "01": "UM", "10": "DEZ", "15": "QUINZE", "30": "TRINTA",
    "2a": "SEGUNDA", "quebraram": "QUEBRAR", "mexeram": "MEXER", "certo": "CERTO",
}


def _plain(text: str) -> str:
    decomposed = unicodedata.normalize("NFKD", text.casefold())
    return "".join(c for c in decomposed if not unicodedata.combining(c))


def pseudo_glosses(sentence: str) -> tuple[str, ...]:
    words = re.findall(r"[a-z0-9]+", _plain(sentence).replace("e-mail", "email"))
    return tuple(LEMMAS.get(w, w.upper()) for w in words if w not in DROPPED)


def sentence_from_folder(folder: str) -> str:
    """``116_Eu estou sem luz.`` -> ``Eu estou sem luz``."""
    text = re.sub(r"^\d+_", "", folder)
    return " ".join(text.replace("…", " ").split()).rstrip(". ")
