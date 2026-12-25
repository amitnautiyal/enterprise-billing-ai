import json

from pydantic import ValidationError

from models import BillingInquiry

GOOD = {
    "category": "Invoice",
    "urgency": "Normal",
    "references": ["INV-1001"],
    "needsHuman": True,
    "summary": "Asks about an invoice.",
}

CASES = {
    "A good": GOOD,
    "B bad urgency": GOOD | {"urgency": "Urgent!"},
    "C lowercase category": GOOD | {"category": "invoice"},
    "D needsHuman as text": GOOD | {"needsHuman": "yes"},
    "E extra field": GOOD | {"confidence": 0.9},
}

for name, data in CASES.items():  # GOOD | {...} copies and overrides
    try:
        result = BillingInquiry.model_validate_json(json.dumps(data))
        print(name, "-> OK", result.model_dump_json())
    except ValidationError as e:
        err = e.errors()[0]
        print(name, "-> REJECTED", err["loc"], err["msg"])

print(json.dumps(BillingInquiry.model_json_schema(), indent=2))
