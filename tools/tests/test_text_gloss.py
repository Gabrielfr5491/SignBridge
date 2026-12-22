import torch

from train_text_gloss import (
    SentenceTranslator,
    encode,
    make_vocab,
    partition,
    tokenize,
    train,
)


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


def test_combined_sources_keep_earlier_pair_and_exclude_ambiguity(tmp_path):
    from train_text_gloss import load_pairs

    main = tmp_path / "primary.csv"
    main.write_text("pt-br,libras-gloss\nÁgua,ÁGUA\nTenho medo,MEDO\n" +
                    "".join(f"Frase {i},SINAL {i}\n" for i in range(100)), encoding="utf-8")
    other = tmp_path / "other.csv"
    other.write_text("portuguese,libras\nágua, água \nSinto medo,MEDO\nOutro,NOVO\n",
                     encoding="utf-8")
    splits, audit = load_pairs(main, reverse=True, bilingual=other)
    assert audit["additional_unique_pairs"] == 2
    assert audit["ambiguous_source_groups"] == 1
    rows = [pair for split in splits.values() for pair in split]
    assert ("ÁGUA", "Água") in rows and ("NOVO", "Outro") in rows
    assert len(rows) == 102
    assert all(source != "MEDO" for source, _ in rows)
    for split, group in splits.items():
        assert all(partition(source) == split for source, _ in group)


def test_beam_masks_special_tokens_and_stops_at_eos():
    from sentence_beam import decode
    from train_text_gloss import BOS, EOS, PAD

    torch.manual_seed(19)
    model = SentenceTranslator(10, 10).eval()
    source = torch.tensor([[BOS, 5, EOS, PAD], [BOS, 7, 8, EOS]])
    with torch.no_grad():
        model.output.weight.zero_()
        model.output.bias.zero_()
        model.output.bias[EOS] = 10
        model.output.bias[PAD] = 20
        model.output.bias[BOS] = 20
    for width in (1, 4):
        result = decode(model, source, width)
        assert result[:, 0].tolist() == [BOS, BOS]
        assert result[:, 1:].eq(EOS).all()
        assert result.size(1) <= 3
