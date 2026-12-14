import logging
from contextlib import (
    asynccontextmanager,  # turns a function into a setup/teardown block
)
from typing import Annotated

from fastapi import Depends, FastAPI

from classifier import Classifier, StubClassifier
from errors import add_error_handling
from models import BillingInquiry, InquiryRequest
from settings import Settings, get_settings

logger = logging.getLogger("uvicorn.error")  # the server's logger, so messages show in its console

# Code before "yield" runs at startup; code after it runs at shutdown
@asynccontextmanager
async def lifespan(app: FastAPI):
    settings = get_settings()                # an invalid value raises here and stops startup
    logger.info("Effective settings: %s", settings.model_dump())   # no secrets in here yet
    yield                                    # the application serves requests now
    logger.info("Classifier service stopping")

app = FastAPI(title="Billing classifier service", lifespan=lifespan)
add_error_handling(app)

# Provider: decides which classifier to build. FastAPI supplies the settings
async def get_classifier(settings: Annotated[Settings, Depends(get_settings)]) -> Classifier:
    return StubClassifier(settings.model)


@app.get("/health")
async def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/classify")
async def classify(
    request: InquiryRequest,
    classifier: Annotated[Classifier, Depends(get_classifier)],   # injected
) -> BillingInquiry:
    return await classifier.classify(request.message)