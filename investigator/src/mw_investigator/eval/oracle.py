from __future__ import annotations

from typing import Any

import httpx

from ..contracts.case import EvalCase
from ..contracts.oracle import OracleAnomaly, OracleSnapshot


class LiveOracleError(Exception):
    """The REST oracle could not compute the expected values for a case."""


class LiveOracle:
    """Compute expected values from the API's REST endpoints, independently of MCP tools."""

    def __init__(
        self,
        base_url: str,
        *,
        timeout: float = 30.0,
        transport: httpx.AsyncBaseTransport | None = None,
    ) -> None:
        self._client = httpx.AsyncClient(
            base_url=base_url.rstrip("/"),
            timeout=httpx.Timeout(timeout),
            transport=transport,
        )
        self._properties: list[dict[str, Any]] | None = None
        self._details: dict[str, dict[str, Any]] = {}
        self._anomalies: list[dict[str, Any]] | None = None

    async def snapshot(self, case: EvalCase) -> OracleSnapshot:
        oracle = case.oracle
        try:
            if oracle.kind == "none":
                return OracleSnapshot()
            if oracle.kind == "portfolio":
                properties = await self._list_properties()
                return OracleSnapshot(
                    propertyCount=len(properties),
                    meterCount=sum(_meter_count(entry) for entry in properties),
                )
            if oracle.kind == "anomalies":
                anomalies = await self._list_anomalies()
                selected = [
                    anomaly
                    for anomaly in anomalies
                    if oracle.serial is None or anomaly.get("serialNumber") == oracle.serial
                ]
                return OracleSnapshot(
                    anomalies=[OracleAnomaly.model_validate(anomaly) for anomaly in selected]
                )
            if oracle.kind == "meter_reading":
                meter = await self._find_meter(oracle.serial or "")
                return OracleSnapshot(latestValue=float(meter["latestReading"]))
            if oracle.kind == "property_meters":
                detail = await self._find_property(oracle.property or "")
                return OracleSnapshot(
                    meterSerials=[
                        str(meter["serialNumber"]) for meter in detail.get("meters", [])
                    ]
                )
        except (httpx.HTTPError, KeyError, TypeError, ValueError) as exc:
            raise LiveOracleError(f"{case.id}: {exc}") from exc

        raise LiveOracleError(f"{case.id}: unsupported oracle kind {oracle.kind!r}")

    async def _list_properties(self) -> list[dict[str, Any]]:
        if self._properties is None:
            payload = await self._get("/api/properties")
            if not isinstance(payload, list):
                raise LiveOracleError("GET /api/properties did not return a list")
            self._properties = [item for item in payload if isinstance(item, dict)]
        return self._properties

    async def _list_anomalies(self) -> list[dict[str, Any]]:
        if self._anomalies is None:
            payload = await self._get("/api/anomalies")
            if not isinstance(payload, list):
                raise LiveOracleError("GET /api/anomalies did not return a list")
            self._anomalies = [item for item in payload if isinstance(item, dict)]
        return self._anomalies

    async def _property_detail(self, property_id: str) -> dict[str, Any]:
        if property_id not in self._details:
            payload = await self._get(f"/api/properties/{property_id}")
            if not isinstance(payload, dict):
                raise LiveOracleError("GET /api/properties/{id} did not return an object")
            self._details[property_id] = payload
        return self._details[property_id]

    async def _find_property(self, name: str) -> dict[str, Any]:
        matches = [
            entry
            for entry in await self._list_properties()
            if str(entry.get("name", "")).casefold() == name.casefold()
        ]
        if len(matches) != 1:
            raise LiveOracleError(f"expected one property named {name!r}, found {len(matches)}")
        return await self._property_detail(str(matches[0]["id"]))

    async def _find_meter(self, serial: str) -> dict[str, Any]:
        for summary in await self._list_properties():
            detail = await self._property_detail(str(summary["id"]))
            for meter in detail.get("meters", []):
                if meter.get("serialNumber") == serial:
                    return meter
        raise LiveOracleError(f"meter {serial!r} was not found")

    async def _get(self, path: str) -> Any:
        response = await self._client.get(path)
        if response.status_code != httpx.codes.OK:
            raise LiveOracleError(f"GET {path} returned {response.status_code}")
        return response.json()

    async def aclose(self) -> None:
        await self._client.aclose()

    async def __aenter__(self) -> LiveOracle:
        return self

    async def __aexit__(self, *exc_info: object) -> None:
        await self.aclose()


def _meter_count(entry: dict[str, Any]) -> int:
    value = entry.get("meterCount", 0)
    return int(value) if isinstance(value, (int, float)) else 0
