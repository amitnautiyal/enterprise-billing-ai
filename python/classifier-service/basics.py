from dataclasses import dataclass, field
from enum import StrEnum


class Urgency(StrEnum):
    LOW = "Low"
    NORMAL = "Normal"
    HIGH = "High"


@dataclass(frozen=True)
class Inquiry:
    message: str
    urgency: Urgency = Urgency.LOW
    references: list[str] = field(default_factory=list)


def add_ref(ref: str, refs: list[str] | None = None) -> list[str]:
    if refs is None:
        refs = []        # a new list on every call
    refs.append(ref)
    return refs


def with_refs_not_low(items: list[Inquiry]) -> list[str]:
    return [i.message for i in items if i.references and i.urgency != Urgency.LOW]


if __name__ == "__main__":          # runs only when executed, not when imported
    print(add_ref("INV-1001"))                                   # 1
    print(add_ref("CN-77"))                                      # 2

    bad = Inquiry(message=12345, urgency="Urgent!")
    print(bad)                                                   # 3

    good = Inquiry("Where is INV-1001?", Urgency.HIGH, ["INV-1001"])
    good.references.append("INV-2002")
    print(good.references)                                       # 4
    print(with_refs_not_low([good, bad]))                        # 5

    print(Urgency.LOW == "Low", Urgency.HIGH > Urgency.NORMAL)   # 6