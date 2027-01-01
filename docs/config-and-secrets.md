# Configuration and secrets (Week 1 baseline)

This is learning-programme portfolio work, not employer production experience.

## Current configuration

Section `Ai` in `appsettings.json`:

| Key | Meaning | Notes |
|---|---|---|
| `Endpoint` | Model server URL | Local Ollama today |
| `Model` | Model name | A wrong value fails at call time and returns 500 |
| `Temperature` | Sampling for chat | 0.2. The structured endpoint fixes 0 in code |
| `MaxOutputTokens` | Output cap | Must also cover thinking tokens if a reasoning model is used |
| `TimeoutSeconds` | Application deadline per call (1 to 90) | The HTTP client's own timeout (default 100 s) must stay higher |
| `MaxConcurrentCalls` | Limiter permits | Match the backend's real parallelism |
| `MaxQueuedCalls` | Limiter queue | Keep small; worst latency is about (permits + queue) x service time |
| `RetryAfterSeconds` | `Retry-After` value on a 503 | An estimate |

- Options are validated at startup (`ValidateDataAnnotations`, `ValidateOnStart`), so a bad value stops the app at launch instead of failing on the first request.
- The limiter values are read once at startup. Changing them needs a restart.
- The time a request waits in the limiter queue is not covered by `TimeoutSeconds`.

## Where values come from (later wins)

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. User secrets (Development only)
4. Environment variables (`Ai__TimeoutSeconds`: a double underscore for nesting)
5. Command-line arguments

Lesson from Day 4: an environment variable set in a different terminal than the one running the app had no effect, and the cause took days to find. Set it in the shell that starts the app, and log the effective non-secret values at startup (not yet implemented).

## Secrets

- The SQL connection string is the only secret. Locally it is in user secrets (ID `billing-ai-local`), shared by the API, ingestion and retrieval evaluation.
- Never commit keys or tokens. Keep them out of `appsettings.json`.
- Development: `dotnet user-secrets` (stored outside the repository).
- Azure: Key Vault, and prefer Entra ID with managed identity over API keys where the service supports it. Verify the current SDK and role names when Azure is introduced (Week 5, again in Week 9).
- Do not log keys. Do not log prompts or responses by default; if needed for diagnosis, make it opt-in, redacted, access-controlled and time-limited.
- Before creating paid resources, set a budget alert and usage limits (see the cost guardrail in `CourseContext.md`).

## Environments (plan)

| Environment | Model | Configuration | Secrets |
|---|---|---|---|
| Development | Local Ollama | `appsettings.Development.json`, environment variables | User secrets (none needed yet) |
| Test | Fake `IChatClient` | In-memory configuration in tests | None |
| Azure (later) | Azure OpenAI / Foundry | Environment variables or app configuration | Managed identity, Key Vault |
