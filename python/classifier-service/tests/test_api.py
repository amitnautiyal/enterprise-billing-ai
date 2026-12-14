import pytest
from fastapi.testclient import TestClient  # in-memory test host
from pydantic import ValidationError

from main import app, get_classifier
from settings import get_settings


class FailingClassifier:                     # fake that always fails
    async def classify(self, message: str):
        raise RuntimeError("internal-detail")


# A fixture is shared setup and teardown; tests receive it by naming it as a parameter
@pytest.fixture
def client():
    get_settings.cache_clear()               # don't reuse settings from another test
    with TestClient(app) as test_client:     # "with" runs the lifespan
        yield test_client                    # the test runs here
    app.dependency_overrides.clear()         # remove fakes afterwards


def test_health(client):
    assert client.get("/health").json() == {"status": "ok"}


def test_classify_returns_the_contract_fields(client):
    response = client.post("/classify", json={"message": "Where is INV-1001?"})
    assert response.status_code == 200
    assert set(response.json()) == {"category", "urgency", "references",
                                    "needsHuman", "summary"}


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