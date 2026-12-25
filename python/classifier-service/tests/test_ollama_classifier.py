import asyncio
import json
import time

import httpx
import pytest
from classifier import (
    RESPONSE_FORMAT,
    ModelOutputError,
    OllamaClassifier,
    ProviderMisconfigured,
    ProviderRejected,
    ProviderTimeout,
    ProviderUnavailable,
)
from openai import APIConnectionError, APIStatusError, APITimeoutError, NotFoundError
from tests.fakes import FakeClient, make_reply

# A made-up request: the SDK's exceptions need one, nothing is sent
REQUEST = httpx.Request("POST", "http://test/v1/chat/completions")

# A valid model reply, as JSON text
GOOD = json.dumps(
    {
        "category": "Invoice",
        "urgency": "Normal",
        "references": ["INV-1001"],
        "needsHuman": True,
        "summary": "Asks about an invoice.",
    }
)


# Runs one classification against a fake client and returns the result
def classify(client, timeout: float = 5.0):
    classifier = OllamaClassifier(
        client, model="test-model", max_output_tokens=300, timeout_seconds=timeout
    )
    return asyncio.run(classifier.classify("Where is INV-1001?"))


def test_valid_reply_is_returned_and_request_is_constrained():
    client = FakeClient(reply=make_reply(GOOD))
    result = classify(client)
    assert result.category == "Invoice" and result.needs_human is True
    sent = client.calls[0]  # what we sent to the "model"
    assert sent["response_format"]["type"] == "json_schema"  # schema is requested
    assert sent["temperature"] == 0 and sent["max_tokens"] == 300


def test_truncated_reply_is_rejected():
    # Cut off at the token limit: the text may even look like valid JSON, so check the reason
    client = FakeClient(reply=make_reply(GOOD, finish_reason="length"))
    with pytest.raises(ModelOutputError):  # like Assert.Throws
        classify(client)


def test_reply_that_breaks_the_contract_is_rejected():
    bad = json.dumps({"category": "invoice"})  # wrong casing and missing fields
    with pytest.raises(ModelOutputError):
        classify(FakeClient(reply=make_reply(bad)))


def test_reply_with_no_content_is_rejected():
    with pytest.raises(ModelOutputError):
        classify(FakeClient(reply=make_reply(None)))


# One test body, run once per row: (SDK exception, our expected exception)
@pytest.mark.parametrize(
    "sdk_error, expected",
    [
        (APIConnectionError(request=REQUEST), ProviderUnavailable),
        (APITimeoutError(request=REQUEST), ProviderTimeout),
        (
            NotFoundError(
                "x", response=httpx.Response(404, request=REQUEST), body=None
            ),
            ProviderMisconfigured,
        ),
        (
            APIStatusError(
                "x", response=httpx.Response(500, request=REQUEST), body=None
            ),
            ProviderRejected,
        ),
    ],
    ids=["connection", "sdk-timeout", "model-not-found", "provider-500"],
)
def test_sdk_errors_are_translated(sdk_error, expected):
    with pytest.raises(expected) as info:  # "info" holds the exception that was raised
        classify(FakeClient(error=sdk_error))
    # "from None" leaves no cause and hides the context, so the SDK's error body
    # (which can echo our prompt) can never appear in a traceback
    assert info.value.__cause__ is None
    assert info.value.__suppress_context__ is True


def test_deadline_cancels_the_pending_call():
    client = FakeClient(reply=make_reply(GOOD), delay=5)  # would take 5 s
    started = time.perf_counter()
    with pytest.raises(ProviderTimeout):
        classify(client, timeout=0.05)  # deadline of 50 ms
    assert time.perf_counter() - started < 1  # gave up early
    assert client.cancelled is True  # and cancelled the call


def test_the_model_is_only_asked_for_the_five_classification_fields():
    # model and usage are measured by the service. The model must never be asked to produce them
    properties = RESPONSE_FORMAT["json_schema"]["schema"]["properties"]
    assert set(properties) == {
        "category",
        "urgency",
        "references",
        "needsHuman",
        "summary",
    }


def test_model_output_cannot_carry_service_metadata():
    # If the model tried to write its own "model" field, the strict contract rejects the whole reply
    sneaky = json.dumps({**json.loads(GOOD), "model": "gpt-9"})
    with pytest.raises(ModelOutputError):
        classify(FakeClient(reply=make_reply(sneaky)))
