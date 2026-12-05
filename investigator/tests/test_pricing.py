from __future__ import annotations

from pathlib import Path

import pytest

from mw_investigator.agent.pricing import Pricing, PricingError

REPO = Path(__file__).resolve().parents[2]
PRICING_PATH = REPO / "investigator" / "pricing.toml"


def test_pricing_loads_and_computes_cost() -> None:
    pricing = Pricing.load(PRICING_PATH)

    assert pricing.cost_usd("gpt-4o-mini", 1_000_000, 1_000_000) == 0.75
    assert pricing.cost_usd("gpt-4o-mini", 0, 0) == 0.0


def test_an_unknown_model_fails_loudly() -> None:
    pricing = Pricing.load(PRICING_PATH)

    with pytest.raises(PricingError):
        pricing.cost_usd("not-a-configured-model", 1, 1)

    with pytest.raises(PricingError):
        pricing.require("not-a-configured-model")
