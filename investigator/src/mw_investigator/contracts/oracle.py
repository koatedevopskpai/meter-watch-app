from __future__ import annotations

from pydantic import BaseModel, ConfigDict, Field


class OracleModel(BaseModel):
    model_config = ConfigDict(extra="ignore", populate_by_name=True)


class OracleAnomaly(OracleModel):
    serial_number: str = Field(alias="serialNumber")
    property_name: str = Field(alias="propertyName")
    change_percent: float = Field(alias="changePercent")


class OracleSnapshot(OracleModel):
    property_count: int | None = Field(default=None, alias="propertyCount")
    meter_count: int | None = Field(default=None, alias="meterCount")
    anomalies: list[OracleAnomaly] = Field(default_factory=list)
    meter_serials: list[str] = Field(default_factory=list, alias="meterSerials")
    latest_value: float | None = Field(default=None, alias="latestValue")
