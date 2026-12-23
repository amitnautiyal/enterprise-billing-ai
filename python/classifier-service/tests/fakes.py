import asyncio
import json
from types import SimpleNamespace  # a quick object with whatever attributes we give it

from classifier import OllamaClassifier


# Stands in for AsyncOpenAI. The code under test calls client.chat.completions.create(...)
class FakeClient:
    def __init__(self, reply=None, error=None, delay: float = 0.0):
        self._reply = reply          # what a successful call returns
        self._error = error          # an exception to raise instead
        self._delay = delay          # seconds to "think" before answering
        self.calls = []              # the keyword arguments of every request received
        self.cancelled = False       # becomes True if the pending call is cancelled
        # Builds the chain client.chat.completions.create
        self.chat = SimpleNamespace(completions=SimpleNamespace(create=self._create))

    async def _create(self, **kwargs):
        self.calls.append(kwargs)
        if self._delay:
            try:
                await asyncio.sleep(self._delay)
            except asyncio.CancelledError:   # a deadline or disconnect cancelled us
                self.cancelled = True
                raise                        # always pass cancellation on
        if self._error is not None:
            raise self._error
        return self._reply


# Builds an object shaped like the SDK's response
def make_reply(content, finish_reason="stop", prompt_tokens=191, completion_tokens=39,
               model="test-model"):
    return SimpleNamespace(
        model=model,        # the SDK's reply always names the model that answered
        choices=[SimpleNamespace(message=SimpleNamespace(content=content),
                                 finish_reason=finish_reason)],
        usage=SimpleNamespace(prompt_tokens=prompt_tokens,
                              completion_tokens=completion_tokens),
    )

# A valid model reply, as JSON text
GOOD_JSON = json.dumps({"category": "Invoice", "urgency": "Normal", "references": ["INV-1001"],
                        "needsHuman": True, "summary": "Asks about an invoice."})


# A real OllamaClassifier wired to a fake SDK client
def classifier_for(fake_client: FakeClient) -> OllamaClassifier:
    return OllamaClassifier(fake_client, model="test-model", max_output_tokens=300,
                            timeout_seconds=5.0)