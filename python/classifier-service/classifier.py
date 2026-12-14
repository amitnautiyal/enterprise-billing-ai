from typing import Protocol  # interface

from models import BillingInquiry, Category, Urgency


class Classifier(Protocol):        # like an interface: any class with this method fits
    async def classify(self, message: str) -> BillingInquiry: ...


class StubClassifier:
    def __init__(self, model: str):   # constructor; "self" is C#'s "this"
        self.model = model

    async def classify(self, message: str) -> BillingInquiry:
        return BillingInquiry(
            category=Category.OTHER, urgency=Urgency.LOW, references=[],
            needs_human=True,
            summary=f"Stub for {self.model}: no model was called.",   # f"" is C#'s $""
        )