from __future__ import annotations

import pytest
from pydantic import ValidationError

from mw_investigator.config import Settings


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
