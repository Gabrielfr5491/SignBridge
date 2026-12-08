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
