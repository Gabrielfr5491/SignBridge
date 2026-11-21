"""Canonical ordered 40-concept MVP vocabulary matching MvpSemanticSeedCatalog.cs."""

from __future__ import annotations

MVP_CONCEPT_IDS: tuple[str, ...] = (
    # 2.1 Saudações e Cortesia (6)
    "GREETING_HELLO",
    "COURTESY_THANK_YOU",
    "COURTESY_PLEASE",
    "COURTESY_SORRY",
    "RESPONSE_YES",
    "RESPONSE_NO",
    # 2.2 Pronomes e Núcleo Frasal (7)
    "PRONOUN_I",
    "PRONOUN_YOU",
    "VERB_WANT",
    "NOUN_WATER",
    "VERB_NEED",
    "VERB_UNDERSTAND",
    "VERB_WAIT",
    # 2.3 Verbos Direcionais (4)
    "VERB_HELP",
    "VERB_GIVE",
    "VERB_ASK",
    "VERB_TELL",
    # 2.4 Apoio à Triagem Médica (10)
    "SYMPTOM_PAIN",
    "NOUN_HEAD",
    "NOUN_CHEST",
    "NOUN_STOMACH",
    "NOUN_DOCTOR",
    "NOUN_HOSPITAL",
    "NOUN_MEDICINE",
    "URGENCY_EMERGENCY",
    "STATUS_BETTER",
    "STATUS_WORSE",
    # 2.5 Interseção Direta com MINDS-Libras (10)
    "NOUN_BATHROOM",
    "NOUN_FEAR",
    "ADJ_BAD",
    "NOUN_VACCINE",
    "NOUN_WILL",
    "NOUN_STUDENT",
    "VERB_KNOW",
    "NOUN_APPLE",
    "NUM_FIVE",
    "NOUN_NOISE",
    # 2.6 Conceitos Cotidianos / Regionalismos (3)
    "NOUN_HOME",
    "NOUN_FAMILY",
    "NOUN_WORK",
)

CONCEPT_TO_INDEX: dict[str, int] = {
    concept_id: idx for idx, concept_id in enumerate(MVP_CONCEPT_IDS)
}
