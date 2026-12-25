# ADR 0002: Should the Python classifier service exist?

- **Status:** Proposed (draft for review)
- **Date:** 2026-12-23
- **Scope:** Learning-programme portfolio work, not employer production experience

## Context

`BillingAI.Api` classifies a billing message with one model call and then applies a guard (`InquiryPolicy`). `IChatClient` already does that call in-process. Week 2 added a FastAPI service that does the same call from Python, selected by `Classification:Provider`.

No current requirement needs Python for this call. The service was built to learn how to run and integrate a Python AI service.

## Options

| Option | For | Against |
|---|---|---|
| A. Keep both, default `InProcess` | Keeps the integration work as a reference for later Python components | Two implementations to maintain |
| B. Remove the Python service | Least code and operations | Loses a working, tested integration example |
| C. Make Python the default | Exercises the service more | Adds a network hop and a failure point for no functional gain |

## Decision

**Option A.** Keep the service as a learning exercise. `InProcess` stays the default. For a real product with only this requirement, I would choose option B.

## Evidence: parity run

12 cases (8 tuned, 4 held-out), v2 prompt (hash `3ab20056f05e`), temperature 0, `llama3.2:3b`, both real classifiers, 3 interleaved passes after a warm-up call. Run twice with the same scores and differences.

Scores are category, urgency, needsHuman, references. Both sides and all passes were the same.

| Set | Raw | Guarded |
|---|---|---|
| Tuned (8) | 4, 6, 6, 6 | 5, 8, 8, 8 |
| Held-out (4) | 2, 2, 2, 4 | 2, 3, 4, 4 |

- Field values matched on every case. No failures, and no input token mismatches.
- 10 of 12 cases were also identical in output token count. Cases 7 and 8 varied on both sides, with the same two counts each. Cause not investigated.
- Median latency over the 10 identical cases: 4.40 s .NET and 4.32 s Python (run 1), 5.30 s and 5.28 s (run 2). No difference is visible above the variation between runs.

### Limits of this evidence

Twelve cases, one small local model, one machine, sequential calls. It says nothing about behaviour under load, with a hosted model, or about the chat and stream endpoints.

## What parity took

- A trailing newline, then CRLF versus LF, changed answers. Neither changed the input token count (191).
- The C# raw string took its line endings from the source file, so different checkouts could send different prompts.
- Fix: a canonical LF file, equality tests on both sides, a test of the prompt actually sent by .NET, and a prompt hash logged at startup.
- The first equality test passed while the classifier still sent its old string. Test what is sent, not only the constant.
- The .NET prompt changed from CRLF to LF. Raw tuned urgency and needsHuman were 7/8 in Week 1 and are 6/8 now. The line endings are a likely cause, but this was not isolated. Guarded scores for both fields stayed 8/8.

## Costs of keeping it

- Second language, dependency set, test suite and deployment unit
- Extra hop with its own timeout, error mapping and request ID handling
- A shared response contract that both sides must version
- The prompt is held in two places (checked by tests), and the output schemas are generated separately from C# and Pydantic types (not compared)
- No authentication or readiness endpoint yet, so it stays on `127.0.0.1`
- With `Provider=Python`, the prompt hash in the .NET log is not the prompt that served the request

## Revisit when

- A needed capability is available, or much better, only in Python
- A separate team needs its own release cycle, or the component needs to scale independently
- The Python evaluation service (Week 10) or agent workflow (Week 11) is built
- Before containerising (Week 12): remove the Python classifier if nothing above applies
