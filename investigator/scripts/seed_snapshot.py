"""Write fixtures/seed.json from a running seeded Meter Watch API."""

from __future__ import annotations

import asyncio
import json
import os
from datetime import UTC, datetime
from pathlib import Path

import httpx

BASE_URL = os.getenv("METERWATCH_BASE_URL", "http://127.0.0.1:8080")
OUT = Path(__file__).resolve().parents[1] / "fixtures" / "seed.json"


async def main() -> None:
    async with httpx.AsyncClient(base_url=BASE_URL, timeout=30.0) as client:
        properties = (await client.get("/api/properties")).json()
        details = []
        for summary in properties:
            details.append((await client.get(f"/api/properties/{summary['id']}")).json())
        anomalies = (await client.get("/api/anomalies")).json()

    meters: dict[str, dict] = {}
    property_entries = []

    for detail in details:
        serials = []
        for meter in detail["meters"]:
            serials.append(meter["serialNumber"])
            meters[meter["serialNumber"]] = {
                "property": detail["name"],
                "utilityType": meter["utilityType"],
                "unit": meter["unit"],
                "latestValue": meter["latestReading"],
                "latestReadingDate": meter["latestReadingDate"],
            }
        property_entries.append(
            {
                "name": detail["name"],
                "meterCount": len(detail["meters"]),
                "meters": serials,
            }
        )

    snapshot = {
        "generatedAt": datetime.now(UTC).isoformat(),
        "propertyCount": len(properties),
        "meterCount": sum(property_["meterCount"] for property_ in property_entries),
        "properties": sorted(property_entries, key=lambda entry: entry["name"]),
        "meters": dict(sorted(meters.items())),
        "anomalies": [
            {
                "serialNumber": anomaly["serialNumber"],
                "propertyName": anomaly["propertyName"],
                "utilityType": anomaly["utilityType"],
                "unit": anomaly["unit"],
                "latestValue": anomaly["latestValue"],
                "baselineAverage": anomaly["baselineAverage"],
                "changePercent": anomaly["changePercent"],
                "baselineSampleCount": anomaly["baselineSampleCount"],
            }
            for anomaly in anomalies
        ],
    }

    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(snapshot, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {OUT}")


if __name__ == "__main__":
    asyncio.run(main())
