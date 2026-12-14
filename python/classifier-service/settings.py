from functools import lru_cache  # remembers a function's result

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    # Each field is read from an environment variable starting CLASSIFIER_
    model_config = SettingsConfigDict(env_prefix="CLASSIFIER_")

    model: str = "llama3.2:3b"
    timeout_seconds: float = Field(default=60, gt=0, le=300)   # over 0, at most 300


@lru_cache                         # created once, then reused, like a singleton
def get_settings() -> Settings:
    return Settings()