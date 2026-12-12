import io
import zipfile

import pytest

import minds_rgb_subset as subset


class MockResponse(io.BytesIO):
    def __init__(self, content, status, headers):
        super().__init__(content)
        self.status = status
        self.headers = headers


def test_remote_zip_reads_only_bounded_validated_ranges(monkeypatch):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as archive:
        archive.writestr("large-unused", b"x" * 200_000)
        archive.writestr("clip.mp4", b"test video payload")
    blob = buf.getvalue()
    transfers = []

    def read_range(request, timeout):
        start, end = map(int, request.headers["Range"].removeprefix("bytes=").split("-"))
        transfers.append(end - start + 1)
        return MockResponse(blob[start:end + 1], 206, {"Content-Range": f"bytes {start}-{end}/{len(blob)}"})

    monkeypatch.setattr(subset.urllib.request, "urlopen", read_range)
    with zipfile.ZipFile(subset.RangeReader("https://example.invalid/sample.zip", len(blob))) as archive:
        assert archive.read("clip.mp4") == b"test video payload"
    assert 0 < sum(transfers) < len(blob)


def test_range_reader_refuses_full_download_response(monkeypatch):
    monkeypatch.setattr(subset.urllib.request, "urlopen", lambda *_args, **_kwargs: MockResponse(b"", 200, {}))
    with pytest.raises(ValueError, match="Unexpected archive range"):
        subset.RangeReader("https://example.invalid/sample.zip", 10_000).read(20)


def test_range_reader_refuses_oversized_read_before_network(monkeypatch):
    def unexpected_network(*_args, **_kwargs):
        pytest.fail("Oversized range reached network")

    monkeypatch.setattr(subset.urllib.request, "urlopen", unexpected_network)
    with pytest.raises(ValueError, match="oversized"):
        subset.RangeReader("https://example.invalid/sample.zip", subset.MAX_MEMBER_BYTES + 1).read()


def test_selection_uses_only_requested_signer_gloss_and_rgb_stream():
    with zipfile.ZipFile(io.BytesIO(), "w") as archive:
        for repetition in reversed(range(1, 6)):
            archive.writestr(f"Sinalizador02/10Cinco/2-10Cinco_{repetition}RGB.mp4", b"")
        archive.writestr("Sinalizador02/10Cinco/2-10Cinco_1Depth.mp4", b"")
        archive.writestr("Sinalizador02/10Cinco/1-10Cinco_1RGB.mp4", b"")
        archive.writestr("__MACOSX/Sinalizador02/10Cinco/2-10Cinco_1RGB.mp4", b"")
        assert [entry.filename[-8] for entry in subset.select_rgb_members(archive, 2, "cinco")] == list("12345")
        with pytest.raises(ValueError, match="Expected five numbered"):
            subset.select_rgb_members(archive, 2, "banheiro")


def test_expanded_catalog_maps_ten_unique_known_concepts():
    from mvp_catalog import CONCEPT_TO_INDEX

    assert len(subset.MVP_OVERLAP) == len(set(subset.MVP_OVERLAP.values())) == 10
    assert set(subset.PILOT_CONCEPTS.items()) <= set(subset.MVP_OVERLAP.items())
    assert set(subset.MVP_OVERLAP.values()) <= set(CONCEPT_TO_INDEX)


def test_explicit_holdout_enforces_people_and_concept_coverage():
    import pandas as pd
    from dataset_miner import split_video_holdout

    rows = pd.DataFrame(
        [{"signer_id": person, "class_index": label}
         for person in ("a", "b", "c", "d") for label in (1, 2)]
    )
    train, val, test = split_video_holdout(rows, ("c",), ("d",))
    assert set(train["signer_id"]) == {"a", "b"}
    assert set(val["signer_id"]) == {"c"}
    assert set(test["signer_id"]) == {"d"}
    assert set(test["split"]) == {"test"}
    with pytest.raises(ValueError, match="separate"):
        split_video_holdout(rows, ("c",), ("c",))
    with pytest.raises(ValueError, match="unavailable"):
        split_video_holdout(rows, ("c",), ("q",))
    incomplete = rows[~((rows.signer_id == "d") & (rows.class_index == 2))]
    with pytest.raises(ValueError, match="Not all labels"):
        split_video_holdout(incomplete, ("c",), ("d",))


def test_range_retries_transient_server_error_without_expanding_range(monkeypatch):
    import urllib.error

    calls = []

    def open_range(request, timeout):
        calls.append(request.headers["Range"])
        if len(calls) == 1:
            raise urllib.error.HTTPError(request.full_url, 503, "try later", None, None)
        return MockResponse(b"clips", 206, {"Content-Range": "bytes 0-4/5"})

    monkeypatch.setattr(subset.urllib.request, "urlopen", open_range)
    monkeypatch.setattr(subset.time, "sleep", lambda _: None)
    assert subset.RangeReader("https://example.invalid/sample.zip", 5).read(4) == b"clip"
    assert calls == ["bytes=0-4", "bytes=0-4"]


def test_video_augmentation_never_enters_held_out_people():
    import pandas as pd
    from dataset_miner import FLAT_SEQUENCE_FLOATS, assemble_video_dataset

    values = [0.0] * FLAT_SEQUENCE_FLOATS
    rows = pd.DataFrame(
        [
            {
                "signer_id": signer,
                "class_index": 1,
                "sample_id": signer,
                "is_augmented": False,
                "features": values,
            }
            for signer in ("a", "b", "c")
        ]
    )
    result = assemble_video_dataset(rows, 2, 42, ("b",), ("c",))
    assert len(result) == 5
    augmented = result[result.is_augmented]
    assert len(augmented) == 2
    assert set(augmented.split) == {"train"}
    assert set(augmented.signer_id) == {"a"}
