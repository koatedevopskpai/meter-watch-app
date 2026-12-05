from __future__ import annotations

import pytest
from pydantic import ValidationError

from mw_investigator.config import LlmSettings, Settings


def test_a_short_service_key_is_rejected() -> None:
    with pytest.raises(ValidationError):
        Settings(_env_file=None, investigator_service_key="short")


def test_a_valid_key_and_url_are_accepted() -> None:
    key = "x" * 32

    settings = Settings(
        _env_file=None,
        base_url="http://127.0.0.1:8080/",
        investigator_service_key=key,
    )

    assert settings.normalized_base_url == "http://127.0.0.1:8080"
    assert settings.investigator_service_key == key


def test_live_model_settings_read_openai_variables(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("OPENAI_API_KEY", "test-key")
    monkeypatch.setenv("OPENAI_BASE_URL", "https://example.test/v1/")
    monkeypatch.setenv("OPENAI_MODEL", "gpt-test")

    settings = LlmSettings(_env_file=None)

    assert settings.api_key == "test-key"
    assert settings.normalized_base_url == "https://example.test/v1"
    assert settings.model == "gpt-test"
    assert settings.temperature == 0.2


def test_live_model_settings_default_to_openai(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("OPENAI_API_KEY", raising=False)
    monkeypatch.delenv("OPENAI_BASE_URL", raising=False)
    monkeypatch.delenv("OPENAI_MODEL", raising=False)
    monkeypatch.delenv("OPENAI_STRUCTURED_OUTPUT", raising=False)

    settings = LlmSettings(_env_file=None)

    assert settings.api_key == ""
    assert settings.normalized_base_url == "https://api.openai.com/v1"
    assert settings.model == "gpt-4o-mini"
    assert settings.structured_output is True


def test_structured_output_can_be_turned_off(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("OPENAI_STRUCTURED_OUTPUT", "false")

    settings = LlmSettings(_env_file=None)

    assert settings.structured_output is False
