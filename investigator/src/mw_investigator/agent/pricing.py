from __future__ import annotations

import tomllib
from dataclasses import dataclass
from pathlib import Path


class PricingError(Exception):
    pass


@dataclass(frozen=True)
class ModelPrice:
    input_per_mtok: float
    output_per_mtok: float


class Pricing:
    def __init__(self, models: dict[str, ModelPrice]) -> None:
        self._models = models

    @classmethod
    def load(cls, path: Path) -> Pricing:
        data = tomllib.loads(path.read_text(encoding="utf-8"))
        raw_models = data.get("models", {})
        models = {
            name: ModelPrice(
                input_per_mtok=float(values["input_per_mtok"]),
                output_per_mtok=float(values["output_per_mtok"]),
            )
            for name, values in raw_models.items()
        }
        if not models:
            raise PricingError(f"no models configured in {path}")
        return cls(models)

    def cost_usd(self, model: str, prompt_tokens: int, completion_tokens: int) -> float:
        price = self._models.get(model)
        if price is None:
            raise PricingError(f"no price configured for model {model!r}")
        cost = (
            prompt_tokens / 1_000_000 * price.input_per_mtok
            + completion_tokens / 1_000_000 * price.output_per_mtok
        )
        return round(cost, 6)

    def require(self, model: str) -> None:
        """Fail before a run starts when the model has no configured price."""
        if model not in self._models:
            raise PricingError(f"no price configured for model {model!r}")
