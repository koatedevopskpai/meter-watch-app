import type { Anomaly, PropertyDetail } from '../api';
import { MeterCard } from './MeterCard';

interface PropertyPanelProps {
  property: PropertyDetail;
  anomalies: Anomaly[];
  writesEnabled: boolean;
  onReadingAdded: () => void;
}

export function PropertyPanel({
  property,
  anomalies,
  writesEnabled,
  onReadingAdded,
}: PropertyPanelProps) {
  const anomalyByMeter = new Map(anomalies.map((anomaly) => [anomaly.meterId, anomaly]));

  return (
    <section className="property-panel" aria-label={`Meters at ${property.name}`}>
      <header className="property-head">
        <div>
          <p className="eyebrow">Property</p>
          <h2>{property.name}</h2>
          <p className="muted">
            {property.addressLine1}
            {property.postcode ? ` · ${property.postcode}` : ''}
          </p>
        </div>
        <div className="property-stats">
          <span>
            {property.meters.length} {property.meters.length === 1 ? 'meter' : 'meters'}
          </span>
          <span>{property.timeZoneId}</span>
        </div>
      </header>

      <div className="meter-grid">
        {property.meters.map((meter) => (
          <MeterCard
            key={meter.id}
            meter={meter}
            anomaly={anomalyByMeter.get(meter.id)}
            writesEnabled={writesEnabled}
            onReadingAdded={onReadingAdded}
          />
        ))}
      </div>
    </section>
  );
}
