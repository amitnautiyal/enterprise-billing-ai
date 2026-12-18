import pytest


def test_safe_incoming_id_is_adopted(client):
    response = client.get(
        "/health", headers={"X-Request-ID": "4bf92f3577b34da6a3ce929d0e0e4736"}
    )
    assert response.headers["X-Request-ID"] == "4bf92f3577b34da6a3ce929d0e0e4736"


# Each of these should be ignored and replaced
@pytest.mark.parametrize(
    "bad",
    [
        "short",
        "x" * 65,
        "has spaces in it 123",
        "id;DROP-TABLE-x",
        "ünïcödé-id-123456".encode(),
    ],
    ids=["too-short", "too-long", "spaces", "punctuation", "non-ascii"],
)
def test_unsafe_incoming_id_is_replaced(client, bad):
    response = client.get("/health", headers={"X-Request-ID": bad})
    assert response.headers["X-Request-ID"] != bad
    assert len(response.headers["X-Request-ID"]) == 32  # our own uuid hex
