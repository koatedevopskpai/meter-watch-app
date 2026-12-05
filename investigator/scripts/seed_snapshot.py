"""Write fixtures/seed.json and fixtures/tool-schemas.json from a running seeded API."""

from __future__ import annotations

import asyncio
import json
import os
from datetime import UTC, datetime
from pathlib import Path

import httpx

BASE_URL = os.getenv("METERWATCH_BASE_URL", "http://127.0.0.1:8080")
FIXTURES = Path(__file__).resolve().parents[1] / "fixtures"


async def main() -> None:
    async with httpx.AsyncClient(base_url=BASE_URL, timeout=30.0) as client:
        properties = (await client.get("/api/properties")).json()
        details = []
        for summary in properties:
            details.append((await client.get(f"/api/properties/{summary['id']}")).json())
        anomalies = (await client.get("/api/anomalies")).json()
        catalogue = (await client.get("/api/mcp/tools")).json()

    meters: dict[str, dict] = {}
    property_entries = []

    for detail in details:
        serials = []
        for meter in detail["meters"]:
            serials.append(meter["serialNumber"])
            meters[meter["serialNumber"]] = {
                "id": meter["id"],
                "property": detail["name"],
                "propertyId": detail["id"],
                "utilityType": meter["utilityType"],
                "unit": meter["unit"],
                "installedOn": meter["installedOn"],
                "latestValue": meter["latestReading"],
                "latestReadingDate": meter["latestReadingDate"],
                "previousReading": meter["previousReading"],
                "previousReadingDate": meter["previousReadingDate"],
            }
        property_entries.append(
            {
                "id": detail["id"],
                "name": detail["name"],
                "addressLine1": detail["addressLine1"],
                "postcode": detail["postcode"],
                "timeZoneId": detail["timeZoneId"],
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
                "meterId": anomaly["meterId"],
                "serialNumber": anomaly["serialNumber"],
                "propertyId": anomaly["propertyId"],
                "propertyName": anomaly["propertyName"],
                "utilityType": anomaly["utilityType"],
                "unit": anomaly["unit"],
                "readingDate": anomaly["readingDate"],
                "latestValue": anomaly["latestValue"],
                "baselineAverage": anomaly["baselineAverage"],
                "changePercent": anomaly["changePercent"],
                "baselineSampleCount": anomaly["baselineSampleCount"],
            }
            for anomaly in anomalies
        ],
    }

    schemas = {
        tool["name"]: {
            "readOnly": tool["readOnly"],
            "outputSchema": tool.get("outputSchema"),
        }
        for tool in catalogue["tools"]
    }

    FIXTURES.mkdir(parents=True, exist_ok=True)
    (FIXTURES / "seed.json").write_text(
        json.dumps(snapshot, indent=2) + "\n",
        encoding="utf-8",
    )
    (FIXTURES / "tool-schemas.json").write_text(
        json.dumps(schemas, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    print(f"wrote {FIXTURES / 'seed.json'} and {FIXTURES / 'tool-schemas.json'}")


if __name__ == "__main__":
    asyncio.run(main())
