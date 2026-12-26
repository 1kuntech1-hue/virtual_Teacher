from functools import lru_cache
from pathlib import Path

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    app_env: str = "development"
    ollama_base_url: str = "http://127.0.0.1:11434"
    ollama_model: str = "gemma3:4b"
    ollama_enabled: bool = True
    request_timeout_seconds: float = Field(default=300.0, gt=0, le=600)
    cors_allowed_origins: str = "http://localhost:3000"
    avatar_worker_base_url: str = ""
    avatar_worker_token: str = ""
    infinitetalk_worker_base_url: str = ""
    infinitetalk_worker_token: str = ""
    model_config = SettingsConfigDict(
        env_file=Path(__file__).resolve().parents[1] / ".env",
        env_file_encoding="utf-8",
        extra="ignore",
    )


@lru_cache
def get_settings() -> Settings:
    return Settings()
