import logging
import re
import time
import traceback
import uuid
from pathlib import Path

from classifier import ClassifierError
from context import request_id_var
from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from starlette.datastructures import MutableHeaders  # lets us edit response headers
from starlette.exceptions import HTTPException  # Starlette is the layer under FastAPI
from starlette.types import (  # type names for ASGI
    ASGIApp,
    Message,
    Receive,
    Scope,
    Send,
)

logger = logging.getLogger("uvicorn.error")

# Accept only a plain, bounded ID: letters, digits and hyphens, 8 to 64 characters.
# Anything else (spaces, newlines, huge values) could forge or flood log lines
SAFE_ID = re.compile(r"[A-Za-z0-9-]{8,64}")


# Returns the caller's X-Request-ID if it is safe, otherwise None
def incoming_request_id(scope: Scope) -> str | None:
    for name, value in scope["headers"]:  # ASGI headers: list of (bytes, bytes)
        if name == b"x-request-id":  # names arrive lower-cased
            text = value.decode("latin-1")  # headers are bytes; latin-1 never fails
            return text if SAFE_ID.fullmatch(text) else None
    return None


# Builds every error response in one shape
def problem(
    request: Request,
    status: int,
    title: str,
    errors: list | None = None,
    headers: dict | None = None,
) -> JSONResponse:
    body = {"title": title, "status": status, "traceId": request.state.request_id}
    if errors:
        body["errors"] = errors
    return JSONResponse(
        body, status_code=status, headers=headers, media_type="application/problem+json"
    )


# Says where an exception was raised, without its message
def where(exc: BaseException) -> str:
    frames = traceback.extract_tb(exc.__traceback__)  # the stack as a list of frames
    if not frames:
        return "unknown"
    last = frames[-1]  # the innermost frame: where it was raised
    return f"{Path(last.filename).name}:{last.name}:{last.lineno}"


# Written against the raw ASGI interface. Unlike @app.middleware("http"), it hands the
# server's "receive" channel to the app unchanged, so the endpoint can see disconnects
class RequestContextMiddleware:
    def __init__(self, app: ASGIApp):
        self.app = app  # the next layer in the pipeline

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if scope["type"] != "http":  # ignore startup/shutdown events
            await self.app(scope, receive, send)
            return

        request_id = (
            incoming_request_id(scope) or uuid.uuid4().hex
        )  # Adopt the caller's ID when it is safe, so both services log the same one
        scope.setdefault("state", {})["request_id"] = (
            request_id  # what request.state reads
        )
        request_id_var.set(request_id)  # every log call in this request can now read it
        started = time.perf_counter()
        status = None  # filled in when the response starts
        response_started = False

        # Wraps "send" so we can record the status and add our header
        async def send_with_id(message: Message) -> None:
            nonlocal status, response_started  # assign to the outer variables
            if message["type"] == "http.response.start":
                response_started = True
                status = message["status"]
                MutableHeaders(scope=message)["X-Request-ID"] = request_id
            await send(message)

        try:
            await self.app(scope, receive, send_with_id)
        except Exception as exc:  # anything nobody else handled
            # Class name and location only: the message and traceback text can contain data
            logger.error(
                "Unhandled %s at %s, request %s",
                type(exc).__name__,
                where(exc),
                request_id,
            )
            if not response_started:
                failure = problem(Request(scope), 500, "An unexpected error occurred.")
                await failure(scope, receive, send_with_id)
        finally:  # runs on success, error and cancellation
            elapsed_ms = (time.perf_counter() - started) * 1000
            # %r quotes the path, so a crafted URL can't forge extra log lines
            logger.info(
                "%s %r -> %s in %.0f ms (request %s)",
                scope["method"],
                scope["path"],
                status,
                elapsed_ms,
                request_id,
            )


def add_error_handling(app: FastAPI) -> None:
    app.add_middleware(
        RequestContextMiddleware
    )  # replaces the old @app.middleware("http")

    # Validation failures: field and message only, never the submitted value
    @app.exception_handler(RequestValidationError)
    async def validation_error(request: Request, exc: RequestValidationError):
        errors = [
            {"field": ".".join(str(part) for part in e["loc"]), "message": e["msg"]}
            for e in exc.errors()
        ]
        return problem(request, 422, "The request is not valid.", errors)

    # 404, 405 and other HTTP errors (headers keeps "Allow" on a 405)
    @app.exception_handler(HTTPException)
    async def http_error(request: Request, exc: HTTPException):
        return problem(request, exc.status_code, str(exc.detail), headers=exc.headers)

    # Every ClassifierError becomes a problem response using its own status and title
    @app.exception_handler(ClassifierError)
    async def classifier_error(request: Request, exc: ClassifierError):
        # The class name and message are safe by construction (status codes and
        # error type names only). Step 5 reviews logging properly
        # 499 means the caller left, which is normal, so INFO. Everything else stays a WARNING
        level = logging.INFO if exc.status == 499 else logging.WARNING
        # logger.log takes the level as its first argument; the rest matches the old warning call
        logger.log(
            level,
            "Classifier failed: %s (%s), request %s",
            type(exc).__name__,
            exc,
            request.state.request_id,
        )
        return problem(request, exc.status, exc.title, headers=exc.headers)
