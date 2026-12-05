from pydantic import AliasChoices, Field, model_validator
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    """Client settings read from METERWATCH_* environment variables."""

    model_config = SettingsConfigDict(
        env_prefix="METERWATCH_",
        env_file=".env",
        extra="ignore",
    )

    base_url: str = "http://127.0.0.1:8080"
    investigator_service_key: str = ""
    request_timeout_seconds: float = Field(default=30.0, gt=0)
    max_retries: int = Field(default=1, ge=0)

    @model_validator(mode="after")
    def _validate_key(self) -> "Settings":
        key = self.investigator_service_key
        if key and len(key) < 32:
            raise ValueError(
                "METERWATCH_INVESTIGATOR_SERVICE_KEY must be at least 32 characters when set."
            )
        return self

    @property
    def normalized_base_url(self) -> str:
        return self.base_url.rstrip("/")


class LlmSettings(BaseSettings):
    """OpenAI-compatible model settings; only live mode reads these."""

    model_config = SettingsConfigDict(
        env_file=".env",
        extra="ignore",
        populate_by_name=True,
    )

    api_key: str = Field(
        default="",
        validation_alias=AliasChoices("OPENAI_API_KEY", "INVESTIGATOR_LLM_API_KEY"),
    )
    base_url: str = Field(
        default="https://api.openai.com/v1",
        validation_alias=AliasChoices("OPENAI_BASE_URL", "INVESTIGATOR_LLM_BASE_URL"),
    )
    model: str = Field(
        default="gpt-4o-mini",
        validation_alias=AliasChoices("OPENAI_MODEL", "INVESTIGATOR_LLM_MODEL"),
    )
    temperature: float = Field(default=0.2, ge=0.0, le=2.0)
    timeout_seconds: float = Field(default=60.0, gt=0)
    max_retries: int = Field(default=1, ge=0)
    structured_output: bool = Field(
        default=True,
        validation_alias=AliasChoices(
            "OPENAI_STRUCTURED_OUTPUT",
            "INVESTIGATOR_LLM_STRUCTURED_OUTPUT",
        ),
    )

    @property
    def normalized_base_url(self) -> str:
        return self.base_url.rstrip("/")
