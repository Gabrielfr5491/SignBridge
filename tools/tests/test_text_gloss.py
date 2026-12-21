import torch
from train_text_gloss import SentenceTranslator, encode, make_vocab, partition, tokenize, train


def test_normalization_keeps_meaning_and_groups_duplicate_source():
    assert tokenize("Não, onde?") == ["Não", ",", "onde", "?"]
    assert partition(" Onde  fica? ") == partition("onde fica?")


def test_model_shape_and_one_epoch_smoke():
    torch.manual_seed(7)
    vocab = make_vocab(["QUERER ÁGUA", "QUERER ÁGUA"], 1)
    mapping = {t: i for i, t in enumerate(vocab)}
    x = encode("QUERER ÁGUA", mapping).unsqueeze(0)
    model = SentenceTranslator(len(vocab), len(vocab)).eval()
    assert model(x, x[:, :-1]).shape == (1, 3, len(vocab))
    splits = {"train": [("quero água", "QUERER ÁGUA"), ("sim", "SIM")],
              "validation": [("água", "ÁGUA")], "test": [("quero", "QUERER")]}
    _, _, _, metrics = train(splits, epochs=1, eval_limit=1, min_frequency=1)
    assert metrics["test"]["sentence_count"] == 1
