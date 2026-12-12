# ADR 0001: Model access, failure contract and capacity limits

- **Status:** Accepted (portfolio project, Week 1)
- **Date:** 2026-12-12
- **Scope:** `BillingAI.Api` endpoints `/api/chat`, `/api/chat/stream`, `/api/chat/structured`

This is learning-programme portfolio work, not employer production experience.

## Context

The API calls a language model for chat, streaming chat and classification of billing messages. Today the model is local (`llama3.2:3b` on Ollama through OllamaSharp). A hosted model is planned. Testing on Days 3 to 5 found:

- Model output is untrusted. A prompt-injection message beat both prompts on raw output, and the guard fixed it only because the message contained a reference number.
- Valid JSON shape says nothing about correct content, and a stream can end quietly with no finish reason.
- One local call takes about 3.5 s and the backend serves one call at a time, so extra concurrency adds waiting, not throughput. With 20 simultaneous requests and no limiter, 16 were answered (the slowest after 57.6 s) and 4 timed out at 60 s.
- A reasoning model (`qwen3:4b`, thinking on) used about 16 times the output tokens and about 18 times the latency of the same call with thinking off (1029 tokens and 159.3 s against 65 tokens and 8.6 s).

## Decision

1. **Single model boundary.** Application code depends on the `Microsoft.Extensions.AI` `IChatClient` abstraction. Switching provider or model requires an evaluation run, not only a successful build.
2. **Explicit failure contract.**
   - Before the first stream byte, failures map to real statuses: 503 provider down, 504 deadline, 500 misconfiguration.
   - After the first byte the status stays 200. The server sends an in-band `error` event, a missing `done` event means the reply is incomplete, and nothing is saved to history.
   - Structured output cut off by the token cap returns 502 and is never acted on.
3. **The model suggests, code decides.** Classification business rules live in `InquiryPolicy` (`BillingAI.Domain`). The guard only adds escalations, records every override, and has one implementation shared by the API, the unit tests and the evaluation harness.
4. **Bulkhead for model calls.** ASP.NET Core concurrency limiter policy `model`, shared by the three endpoints: 1 permit, 1 queued call. Excess requests are rejected at once with 503, problem JSON and `Retry-After: 8`. A streaming call holds its permit until the stream ends. Values come from configuration and are read at startup.
   Sizing rule: admitted calls = floor(accepted latency / service time) = floor(10 s / 3.5 s) = 2. Permits equal the backend's real parallelism (1) and the rest is queue.
5. **Reasoning models are off by default for classification.** If enabled for a case that justifies it: `MaxOutputTokens` must cover thinking plus the answer, the application deadline and the `HttpClient` timeout must cover the worst case, and the call should sit behind its own capacity limit.
6. **Three test layers.** Deterministic unit tests of the guard and endpoint tests with a fake `IChatClient` run on every build. Model-quality evaluation against a real model runs when the prompt, model or schema changes. Tests are checked with deliberate mutations.

## Alternatives considered

- **No limiter:** simplest, but late callers wait the full deadline and then fail.
- **Longer queue:** raises the worst-case latency of admitted callers.
- **429 instead of 503:** suits per-client limits. This limit protects a shared model, so 503 was chosen.
- **Separate pools per workload** (classification versus chat streaming): not built yet. A long stream can currently block short classifications.
- **Model gateway** (central quotas, authentication, routing): not justified for one service and one provider.
- **Circuit breaker, retries, fallback model:** deferred to Week 12.

## Consequences

- Callers get a fast, explicit answer under overload. Throughput does not change (about 0.27 calls per second on this machine).
- Some requests that could have been served late are refused. Batch callers may need a different policy.
- The `Retry-After` value is an estimate, because the concurrency limiter supplies none. Clients should add jitter.
- The cost of interrupted or cancelled calls is not accounted for yet.

## Revisit when

The provider changes, a hosted deployment with token quotas is introduced, streaming and classification share a deployment under load, or evaluation shows the guard is hiding a prompt regression.
