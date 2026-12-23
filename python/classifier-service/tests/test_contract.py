from pathlib import Path  # for working with file paths

import pytest
from models import ClassifyResponse
from pydantic import ValidationError  # what Pydantic raises on bad data

# This file is in <repo>/python/classifier-service/tests/, so go up to <repo>
CONTRACTS = Path(__file__).resolve().parents[3] / "contracts" / "billing-inquiry"

# Collect the .json files from each folder, in a stable order
VALID = sorted((CONTRACTS / "valid").glob("*.json"))
INVALID = sorted((CONTRACTS / "invalid").glob("*.json"))


# Like [Theory]: runs once per file. ids= puts the file name in the test name
@pytest.mark.parametrize("path", VALID, ids=lambda p: p.stem)
def test_valid_payload_is_accepted(path):
    ClassifyResponse.model_validate_json(path.read_text())   # no exception = pass


@pytest.mark.parametrize("path", INVALID, ids=lambda p: p.stem)
def test_invalid_payload_is_rejected(path):
    with pytest.raises(ValidationError):                   # like Assert.Throws
        ClassifyResponse.model_validate_json(path.read_text())