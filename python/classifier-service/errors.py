import logging
import time
import uuid

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from starlette.exceptions import HTTPException  # Starlette is the layer under FastAPI

logger = logging.getLogger("uvicorn.error")


# Builds every error response in one shape
def problem(request: Request, status: int, title: str,
            errors: list | None = None, headers: dict | None = None) -> JSONResponse:
    body = {"title": title, "status": status, "traceId": request.state.request_id}
    if errors:
        body["errors"] = errors
    return JSONResponse(body, status_code=status, headers=headers,
                        media_type="application/problem+json")


def add_error_handling(app: FastAPI) -> None:
    # Middleware wraps every request, as in ASP.NET Core
    @app.middleware("http")
    async def log_requests(request: Request, call_next):
        request.state.request_id = uuid.uuid4().hex   # like HttpContext.Items
        started = time.perf_counter()
        try:
            response = await call_next(request)       # like await next(context)
        except Exception:                             # anything nobody else handled
            logger.exception("Unhandled error, request %s", request.state.request_id)
            response = problem(request, 500, "An unexpected error occurred.")
        elapsed_ms = (time.perf_counter() - started) * 1000
        # %r quotes the path, so a crafted URL can't forge extra log lines
        logger.info("%s %r -> %s in %.0f ms (request %s)", request.method,
                    request.url.path, response.status_code, elapsed_ms,
                    request.state.request_id)
        response.headers["X-Request-ID"] = request.state.request_id
        return response

    # Validation failures: field and message only, never the submitted value
    @app.exception_handler(RequestValidationError)
    async def validation_error(request: Request, exc: RequestValidationError):
        errors = [{"field": ".".join(str(part) for part in e["loc"]), "message": e["msg"]}
                  for e in exc.errors()]
        return problem(request, 422, "The request is not valid.", errors)

    # 404, 405 and other HTTP errors (headers keeps "Allow" on a 405)
    @app.exception_handler(HTTPException)
    async def http_error(request: Request, exc: HTTPException):
        return problem(request, exc.status_code, str(exc.detail), headers=exc.headers)