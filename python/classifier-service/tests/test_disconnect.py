import asyncio
import json
import logging  # add to the imports at the top of the file

from main import app, get_classifier
from tests.fakes import GOOD_JSON, FakeClient, classifier_for, make_reply


def test_caller_disconnect_cancels_the_model_call_and_returns_499(caplog):
    # Capture INFO and above from the service's logger; without this, INFO lines are dropped
    caplog.set_level(logging.INFO, logger="uvicorn.error")

    fake = FakeClient(
        reply=make_reply(GOOD_JSON), delay=5
    )  # the "model" would take 5 s
    app.dependency_overrides[get_classifier] = lambda: classifier_for(fake)

    # Everything runs inside one event loop, so nothing can be cancelled by the loop shutting down
    async def scenario():
        loop = asyncio.get_running_loop()
        body = json.dumps({"message": "Where is INV-1001?"}).encode()
        disconnect_at = loop.time() + 0.3  # the "caller" leaves after 0.3 s
        body_sent = False
        status = None

        # What the server tells the app about the connection
        async def receive():
            nonlocal body_sent
            if not body_sent:
                body_sent = True
                return {"type": "http.request", "body": body, "more_body": False}
            if loop.time() >= disconnect_at:
                return {"type": "http.disconnect"}  # the caller has gone
            await asyncio.Event().wait()  # nothing yet; the poll cancels this at once

        # What the app sends back; we only keep the status
        async def send(message):
            nonlocal status
            if message["type"] == "http.response.start":
                status = message["status"]

        scope = {
            "type": "http",
            "asgi": {"version": "3.0"},
            "http_version": "1.1",
            "method": "POST",
            "scheme": "http",
            "path": "/classify",
            "raw_path": b"/classify",
            "root_path": "",
            "query_string": b"",
            "headers": [
                (b"content-type", b"application/json"),
                (b"content-length", str(len(body)).encode()),
            ],
            "client": ("test", 1),
            "server": ("test", 80),
        }

        started = loop.time()
        await app(scope, receive, send)
        elapsed = loop.time() - started
        await asyncio.sleep(0.1)  # let the cancellation reach the fake
        return status, elapsed, fake.cancelled

    try:
        status, elapsed, cancelled = asyncio.run(scenario())
    finally:
        app.dependency_overrides.clear()

    assert status == 499  # the "client closed request" response
    assert elapsed < 2  # we stopped waiting soon after the caller left, not after 5 s
    assert cancelled is True  # and the pending model call was cancelled

    records = [r for r in caplog.records if "ClientDisconnected" in r.getMessage()]
    assert records  # positive control: the line was logged at all
    assert all(
        r.levelno == logging.INFO for r in records
    )  # and only at INFO, not WARNING
