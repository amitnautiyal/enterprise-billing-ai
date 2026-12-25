import json
import logging

import httpx
import pytest
from main import app, get_classifier
from openai import APIStatusError
from tests.fakes import GOOD_JSON, FakeClient, classifier_for, make_reply

CANARY = "CANARY-4111-SECRET"  # a fake secret we can search for
MESSAGE = f"Card {CANARY} was charged twice on INV-1001"
REQUEST = httpx.Request("POST", "http://test/v1/chat/completions")

# Each scenario: a name, a function that builds the fake client, and the expected status.
# The canary is placed wherever real data could leak from
SCENARIOS = [
    (
        "success",
        200,
        lambda: FakeClient(
            reply=make_reply(
                json.dumps(
                    {
                        "category": "Invoice",
                        "urgency": "Low",
                        "references": [CANARY],
                        "needsHuman": False,
                        "summary": CANARY,
                    }
                )
            )
        ),
    ),
    (
        "invalid-output",
        502,
        lambda: FakeClient(reply=make_reply(json.dumps({"category": CANARY}))),
    ),
    (
        "truncated",
        502,
        lambda: FakeClient(
            reply=make_reply(f'{{"summary": "{CANARY}', finish_reason="length")
        ),
    ),
    (
        "provider-error",
        502,
        lambda: FakeClient(
            error=APIStatusError(
                f"upstream echoed {CANARY}",
                response=httpx.Response(500, request=REQUEST),
                body={"echo": CANARY},
            )
        ),
    ),
    ("unhandled", 500, lambda: FakeClient(error=RuntimeError(f"boom {CANARY}"))),
]


@pytest.mark.parametrize(
    "status, make_client",
    [(s, m) for _, s, m in SCENARIOS],
    ids=[name for name, _, _ in SCENARIOS],
)
def test_canary_never_reaches_logs_or_error_bodies(client, caplog, status, make_client):
    app.dependency_overrides[get_classifier] = lambda: classifier_for(make_client())
    with caplog.at_level(logging.INFO, logger="uvicorn.error"):  # capture our logger
        response = client.post("/classify", json={"message": MESSAGE})

    assert response.status_code == status
    assert "POST" in caplog.text  # positive control: logging really was captured
    assert CANARY not in caplog.text  # the actual check
    if status != 200:  # a success legitimately returns the summary
        assert CANARY not in response.text


def test_log_line_carries_the_trace_id(client, caplog):
    app.dependency_overrides[get_classifier] = lambda: classifier_for(
        FakeClient(reply=make_reply(GOOD_JSON))
    )
    with caplog.at_level(logging.INFO, logger="uvicorn.error"):
        response = client.post("/classify", json={"message": "Where is INV-1001?"})
    # The summary line written inside the classifier names the same request as the header
    assert f"request={response.headers['X-Request-ID']}" in caplog.text
    assert response.status_code == 200  # the request really succeeded, not just logged


def test_log_line_has_the_input_length_but_not_the_input(client, caplog):
    app.dependency_overrides[get_classifier] = lambda: classifier_for(
        FakeClient(reply=make_reply(GOOD_JSON))
    )
    message = "Where is INV-1001?"  # 18 characters
    with caplog.at_level(logging.INFO, logger="uvicorn.error"):
        client.post("/classify", json={"message": message})
    assert "chars_in=18" in caplog.text  # the shape is logged
    assert message not in caplog.text  # the content is not
