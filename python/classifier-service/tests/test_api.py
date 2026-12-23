import json

import pytest
from fastapi.testclient import TestClient  # in-memory test host
from main import app, get_classifier
from pydantic import ValidationError
from settings import get_settings
from tests.fakes import GOOD_JSON, FakeClient, classifier_for, make_reply


class FailingClassifier:                     # fake that always fails
    async def classify(self, message: str):
        raise RuntimeError("internal-detail")


def test_health(client):
    assert client.get("/health").json() == {"status": "ok"}


def test_classify_returns_the_contract_fields(client):
    fake = FakeClient(reply=make_reply(GOOD_JSON))       # a canned model reply
    app.dependency_overrides[get_classifier] = lambda: classifier_for(fake)
    response = client.post("/classify", json={"message": "Where is INV-1001?"})
    assert response.status_code == 200
    assert set(response.json()) == {"category", "urgency", "references",
                                "needsHuman", "summary", "model", "usage"}


def test_invalid_request_does_not_echo_input(client):
    response = client.post("/classify", json={"message": "Hi", "card": "SECRET-4111"})
    assert response.status_code == 422
    assert response.headers["content-type"] == "application/problem+json"
    assert "SECRET-4111" not in response.text


def test_unhandled_error_returns_safe_500(client):
    app.dependency_overrides[get_classifier] = lambda: FailingClassifier()
    response = client.post("/classify", json={"message": "Hi"})
    assert response.status_code == 500
    assert "internal-detail" not in response.text
    assert response.json()["traceId"] == response.headers["X-Request-ID"]


def test_invalid_setting_stops_startup(monkeypatch):   # monkeypatch undoes changes itself
    monkeypatch.setenv("CLASSIFIER_TIMEOUT_SECONDS", "abc")
    get_settings.cache_clear()
    with pytest.raises(ValidationError), TestClient(app):
        pass                                        # startup should fail before this
    get_settings.cache_clear()

def test_classify_sends_the_model_and_usage_the_provider_reported(client):
    # The provider's reply says "llama3.2:3b" while the classifier is configured as "test-model"
    fake = FakeClient(reply=make_reply(GOOD_JSON, model="llama3.2:3b",
                                       prompt_tokens=191, completion_tokens=39))
    app.dependency_overrides[get_classifier] = lambda: classifier_for(fake)
    body = client.post("/classify", json={"message": "Where is INV-1001?"}).json()
    assert body["model"] == "llama3.2:3b"                      # what answered, not what we asked for
    assert body["usage"] == {"inputTokens": 191, "outputTokens": 39}


def test_classify_omits_usage_when_the_provider_sends_none(client):
    fake = FakeClient(reply=make_reply(GOOD_JSON, prompt_tokens=None, completion_tokens=None))
    app.dependency_overrides[get_classifier] = lambda: classifier_for(fake)
    response = client.post("/classify", json={"message": "Where is INV-1001?"})
    assert response.status_code == 200
    assert "usage" not in response.json()                      # absent, never a guessed zero
    assert response.json()["model"] == "test-model"