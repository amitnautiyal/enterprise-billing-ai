import httpx
import pytest
from main import app, get_classifier
from openai import APIConnectionError, APIStatusError, APITimeoutError
from tests.fakes import FakeClient, classifier_for

# A made-up request: the SDK's exceptions need one, nothing is sent
REQUEST = httpx.Request("POST", "http://test/v1/chat/completions")


# Each row: what the SDK raises, the status we expect, the header we expect (None = absent)
@pytest.mark.parametrize(
    "sdk_error, status, retry_after",
    [
        (APIConnectionError(request=REQUEST), 503, "10"),
        (APITimeoutError(request=REQUEST), 504, None),
        (
            APIStatusError(
                "x", response=httpx.Response(500, request=REQUEST), body=None
            ),
            502,
            None,
        ),
    ],
    ids=["unavailable", "timeout", "rejected"],
)
def test_retry_after_is_sent_only_when_waiting_helps(
    client, sdk_error, status, retry_after
):
    # Real classifier and real error handling; only the SDK client is fake
    app.dependency_overrides[get_classifier] = lambda: classifier_for(
        FakeClient(error=sdk_error)
    )

    response = client.post("/classify", json={"message": "Where is INV-1001?"})

    assert response.status_code == status
    assert (
        response.headers.get("Retry-After") == retry_after
    )  # get() returns None if absent
