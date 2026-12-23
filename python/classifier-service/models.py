from enum import StrEnum
from typing import Annotated  # attaches extra rules to a type

from pydantic import (  # BaseModel and Field are probably imported already
    BaseModel,
    ConfigDict,
    Field,
    StringConstraints,
)
from pydantic.alias_generators import to_camel


class Category(StrEnum):
    INVOICE = "Invoice"
    CREDIT_NOTE = "CreditNote"
    REFUND = "Refund"
    PAYMENT_ISSUE = "PaymentIssue"
    OTHER = "Other"


class Urgency(StrEnum):
    LOW = "Low"
    NORMAL = "Normal"
    HIGH = "High"


class BillingInquiry(BaseModel):
    model_config = ConfigDict(
        alias_generator=to_camel,    # needs_human <-> needsHuman
        validate_by_name=True,
        validate_by_alias=True,
        serialize_by_alias=True,
        extra="forbid",              # reject unknown fields
        strict=True,
    )

    category: Category = Field(description="What the message is mainly about")
    urgency: Urgency = Field(description="How urgent the request is")
    references: list[str] = Field(description="Invoice or credit note numbers quoted in the message")
    needs_human: bool = Field(description="True if a human agent should handle this")
    summary: str = Field(description="One-sentence summary in neutral wording")

class InquiryRequest(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)   # no unknown fields or type conversion

    # Text with surrounding spaces removed, then 1 to 4000 characters
    message: Annotated[str, StringConstraints(strip_whitespace=True,
                                              min_length=1, max_length=4000)]    


class Usage(BaseModel):
    """Token counts measured by the model server. The model never produces these."""
    # strict: the string "191" is rejected instead of silently converted to 191.
    #   This is the mirror image of the .NET NumberHandling.Strict line
    # extra="forbid": an unknown member is rejected (like UnmappedMemberHandling.Disallow)
    model_config = ConfigDict(strict=True, extra="forbid")

    # ge=0: a negative count is a bug in the writer, not a value to pass on
    input_tokens: int = Field(alias="inputTokens", ge=0)
    output_tokens: int = Field(alias="outputTokens", ge=0)


class ClassifyResponse(BillingInquiry):
    """What /classify sends: the five model-produced fields plus metadata the service measured.
    Kept apart from BillingInquiry, which is also the schema the MODEL is told to follow."""
    model: str | None = None        # the model server's name for the model that answered
    usage: Usage | None = None