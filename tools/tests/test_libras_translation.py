from __future__ import annotations

import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "libras_translation"))

from text_tokens import tokens

FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "SignBridge.Tests" / "Fixtures"
EXAMPLES = [line.split("\t") for line in (FIXTURES / "portuguese-tokens.tsv").read_text(encoding="utf-8").splitlines()]


@pytest.mark.parametrize(("text", "expected"), EXAMPLES)
def test_tokens_are_the_ones_the_server_reads(text, expected):
    assert " ".join(tokens(text)) == expected
