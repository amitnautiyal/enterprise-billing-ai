from functools import lru_cache  # remembers a function's result

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    # Each field is read from an environment variable starting CLASSIFIER_
    model_config = SettingsConfigDict(env_prefix="CLASSIFIER_")

    model: str = "llama3.2:3b"
    timeout_seconds: float = Field(default=60, gt=0, le=300)   # over 0, at most 300

    # Ollama's OpenAI-compatible address (override with CLASSIFIER_OLLAMA_BASE_URL)
    ollama_base_url: str = "http://127.0.0.1:11434/v1/"

    # Most tokens the model may generate in one reply: over 0, at most 2000
    max_output_tokens: int = Field(default=300, gt=0, le=2000)


@lru_cache                         # created once, then reused, like a singleton
def get_settings() -> Settings:
    return Settings()