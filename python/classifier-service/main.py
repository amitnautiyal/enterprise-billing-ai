import asyncio
import logging
from contextlib import (
    asynccontextmanager,  # turns a function into a setup/teardown block
)
from typing import Annotated

from fastapi import Depends, FastAPI, Request
from openai import AsyncOpenAI

from classifier import Classifier, ClientDisconnected, OllamaClassifier
from errors import add_error_handling
from models import BillingInquiry, InquiryRequest
from settings import Settings, get_settings

logger = logging.getLogger("uvicorn.error")  # the server's logger, so messages show in its console

# Code before "yield" runs at startup; code after it runs at shutdown
@asynccontextmanager
async def lifespan(app: FastAPI):
    settings = get_settings()                # an invalid value stops startup
    logger.info("Effective settings: %s", settings.model_dump())
    # One client for the whole app, so connections are reused (like IHttpClientFactory's aim)
    async with AsyncOpenAI(
        base_url=settings.ollama_base_url,
        api_key="ollama",                    # required by the SDK, ignored by Ollama
        timeout=settings.timeout_seconds,
        max_retries=0,
    ) as client:
        app.state.openai_client = client     # app.state holds app-wide objects
        yield                                # requests are served here
    logger.info("Classifier service stopping")

app = FastAPI(title="Billing classifier service", lifespan=lifespan)
add_error_handling(app)


# Provider: decides which classifier to build. FastAPI supplies the settings
# Builds a lightweight classifier per request around the shared client
async def get_classifier(
    request: Request,
    settings: Annotated[Settings, Depends(get_settings)],
) -> Classifier:
    return OllamaClassifier(request.app.state.openai_client,
                            settings.model, settings.max_output_tokens, settings.timeout_seconds)

# Returns only when the caller has gone away. Checks every 0.25 s
async def watch_disconnect(http_request: Request) -> None:
    while not await http_request.is_disconnected():
        await asyncio.sleep(0.25)

@app.get("/health")
async def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/classify")
async def classify(
    body: InquiryRequest,                       # the JSON body (was named "request")
    http_request: Request,                      # the raw HTTP request, to see disconnects
    classifier: Annotated[Classifier, Depends(get_classifier)],
) -> BillingInquiry:
    # Start both at once: the model call and the watcher
    work = asyncio.create_task(classifier.classify(body.message))
    watcher = asyncio.create_task(watch_disconnect(http_request))
    try:
        # Wait until the FIRST of the two finishes
        done, _ = await asyncio.wait({work, watcher},
                                     return_when=asyncio.FIRST_COMPLETED)
        if work in done:
            return work.result()                # returns the result, or re-raises our error
        # The caller left first: handled like any other classifier error
        raise ClientDisconnected()
    finally:
        # Whatever is still running is cancelled. Cancelling `work` closes the
        # HTTP call to Ollama. Cancelling a finished task does nothing
        work.cancel()
        watcher.cancel()