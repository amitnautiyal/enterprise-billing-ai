from pathlib import Path

from classifier import (
    INQUIRY_PROMPT,  # adjust to the module that defines INQUIRY_PROMPT
)


def test_python_prompt_equals_canonical_file():
    # Look in each parent folder of this test file for the contracts directory
    root = next(p for p in Path(__file__).resolve().parents if (p / "contracts").is_dir())

    # read_bytes, NOT read_text: read_text silently turns CRLF into LF and would hide the bug
    expected = (root / "contracts" / "prompts" / "inquiry-prompt.txt").read_bytes().decode("utf-8")

    assert INQUIRY_PROMPT == expected