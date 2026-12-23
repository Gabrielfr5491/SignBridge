import base64
import json
from pathlib import Path

import numpy as np
import pytest

from contributed_recordings import FRAME, decode, model_frames, pack
from dataset_miner import FEATURES_PER_FRAME
from uece_sentences import pseudo_glosses

ROOT = Path(__file__).parents[2]
# frontend/src/app/recording/motion.spec.ts writes the same frames and expects the same text.
SHARED = (Path(__file__).parent / "contributed_take.txt").read_text().strip()


def signing(count=30, interval=66):
    take = np.zeros(count, FRAME)
    take["time"] = np.arange(count) * interval
    take["pose"][:, 11] = (2000, -5000, 0)
    take["pose"][:, 12] = (-2000, -5000, 0)
    take["right"][:, :, 0] = np.arange(21) * 50 + 100
    return take


def export(path, *takes, **changes):
    rows = [
        {"id": f"t{i}", "signer": signer, "hand": "left" if signer == "b" else "right", "phrase": "p1", "text": text,
         "sign": None, "layout": 1, "data": base64.b64encode(data.tobytes()).decode()}
        for i, (signer, text, data) in enumerate(takes)
    ]
    path.write_text(json.dumps({"format": "signbridge-recordings", "version": 1, "takes": rows} | changes))
    return path


def test_reads_the_bytes_written_by_the_site():
    take = decode(SHARED)
    assert take["time"].tolist() == [0, 66]
    assert take["pose"][1].reshape(-1).tolist() == [(i - 37) * 100 for i in range(75)]
    assert not take["left"].any()
    assert take["right"][0].reshape(-1).tolist() == [i * 10 + 10 for i in range(63)]
    assert take["face"][0].tolist() == [i * 5 for i in range(52)]


def test_gives_the_frames_the_model_reads():
    frames = model_frames(signing())
    assert frames.shape == (29, FEATURES_PER_FRAME)  # 1.9 seconds at 15 frames per second
    assert frames[0, :3] == pytest.approx([0.5, 0, 0])  # Left shoulder, in shoulder widths from the middle.
    assert not frames[:, 36:99].any()
    assert frames[:, 99:].any()


def test_a_body_that_was_never_seen_is_refused():
    take = signing()
    take["pose"] = 0
    with pytest.raises(ValueError):
        model_frames(take)


def test_packs_the_corpus_that_training_reads(tmp_path):
    source = export(
        tmp_path / "in.json", ("a", "Preciso de ajuda.", signing()), ("b", "Quanto custa?", signing(40)),
        ("b", "Quanto custa?", signing(3)),
    )
    pack(source, tmp_path / "out.npz")
    with np.load(tmp_path / "out.npz") as corpus:
        assert corpus["sentences"].tolist() == ["Preciso de ajuda", "Quanto custa?"]
        assert corpus["signers"].tolist() == ["SITE a", "SITE b"]
        # Both raised the right hand of the test data. The left-handed person is mirrored.
        right_handed, left_handed = np.split(corpus["frames"], corpus["ends"][:1])
        assert right_handed[:, 99:].any() and not right_handed[:, 36:99].any()
        assert left_handed[:, 36:99].any() and not left_handed[:, 99:].any()
        assert corpus["ends"][-1] == len(corpus["frames"])


def test_an_avatar_sign_keeps_its_name(tmp_path):
    source = export(tmp_path / "in.json", ("a", "Banco (dinheiro)", signing()))
    content = json.loads(source.read_text())
    content["takes"][0]["sign"] = "BANCO&DINHEIRO"
    source.write_text(json.dumps(content))
    pack(source, tmp_path / "out.npz")
    with np.load(tmp_path / "out.npz") as corpus:
        assert corpus["sentences"].tolist() == ["BANCO&DINHEIRO"]


def test_a_sign_cut_out_of_a_conversation_teaches_signs_and_never_sentences(tmp_path):
    source = export(
        tmp_path / "in.json", ("a", "Preciso de ajuda.", signing()), ("a", "Banco (dinheiro)", signing()),
        ("a", "Abrir a mente", signing()),
    )
    content = json.loads(source.read_text())
    content["takes"][1]["sign"] = "BANCO&DINHEIRO"
    content["takes"][2] |= {"phrase": None, "sign": "ABRIR_MENTE"}  # confirmed in the translator
    source.write_text(json.dumps(content))
    pack(source, tmp_path / "sentences.npz")
    pack(source, tmp_path / "signs.npz", signs=True)
    with np.load(tmp_path / "sentences.npz") as sentences, np.load(tmp_path / "signs.npz") as signs:
        assert sentences["sentences"].tolist() == ["Preciso de ajuda", "BANCO&DINHEIRO"]
        assert signs["sentences"].tolist() == ["BANCO&DINHEIRO", "ABRIR_MENTE"]


def test_refuses_another_file(tmp_path):
    with pytest.raises(ValueError):
        pack(export(tmp_path / "in.json", format="other"), tmp_path / "out.npz")


def test_every_phrase_of_the_site_has_its_own_target():
    sql = (ROOT / "supabase/migrations/202612220001_recordings.sql").read_text(encoding="utf-8")
    rows = [line.split("'") for line in sql.split("(position,id,subject,text,takes) values")[1].splitlines() if "'" in line]
    targets = [pseudo_glosses(row[5]) for row in rows]
    known = json.loads((ROOT / "tools/uece_sentence_texts.json").read_text(encoding="utf-8"))
    assert len(rows) == 46
    assert all(targets) and len(set(targets)) == 46
    assert not {"_".join(target) for target in targets} & set(known)
