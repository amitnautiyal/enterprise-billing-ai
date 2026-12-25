import json  # converts Python objects to JSON text

import pytest  # the test framework, like xUnit
from models import BillingInquiry  # the class under test
from pydantic import ValidationError  # raised when validation fails

# A valid payload, shared by the tests (a dict is like Dictionary<string, object>)
GOOD = {
    "category": "Invoice",
    "urgency": "Normal",
    "references": ["INV-1001"],
    "needsHuman": True,
    "summary": "Asks about an invoice.",
}


# pytest runs every function whose name starts with test_ (no [Fact] needed)
def test_valid_payload_round_trips():
    # Parse JSON text into the model
    result = BillingInquiry.model_validate_json(json.dumps(GOOD))

    # In code the name is snake_case
    assert result.needs_human is True
    # Converted back to JSON it must equal the original, with camelCase names
    assert json.loads(result.model_dump_json()) == GOOD


def test_text_is_not_accepted_as_boolean():
    bad = GOOD | {"needsHuman": "yes"}  # copy of GOOD with one value replaced

    # Like Assert.Throws<ValidationError>: the indented code must raise it
    with pytest.raises(ValidationError) as error:
        BillingInquiry.model_validate_json(json.dumps(bad))

    # Check it failed for the expected field, not for some other reason
    assert error.value.errors()[0]["loc"] == ("needsHuman",)


def test_lowercase_category_is_not_accepted_as_enum():
    bad = GOOD | {"category": "invoice"}  # copy of GOOD with one value replaced

    # Like Assert.Throws<ValidationError>: the indented code must raise it
    with pytest.raises(ValidationError) as error:
        BillingInquiry.model_validate_json(json.dumps(bad))

    # Check it failed for the expected field, not for some other reason
    assert error.value.errors()[0]["loc"] == ("category",)


def test_extra_field_is_rejected():
    # Since "extraField" isn't in GOOD, '|' adds it as a new key
    bad = GOOD | {"extraField": "testvalue"}

    with pytest.raises(ValidationError) as error:
        BillingInquiry.model_validate_json(json.dumps(bad))

    # Pydantic reports the unknown field name in 'loc' and uses type 'extra_forbidden'
    assert error.value.errors()[0]["loc"] == ("extraField",)
    assert error.value.errors()[0]["type"] == "extra_forbidden"
