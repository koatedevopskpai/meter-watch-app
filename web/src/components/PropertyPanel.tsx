import type { PropertyDetail } from '../api';
import { MeterCard } from './MeterCard';

interface PropertyPanelProps {
  property: PropertyDetail;
  writesEnabled: boolean;
  onReadingAdded: () => void;
}

export function PropertyPanel({ property, writesEnabled, onReadingAdded }: PropertyPanelProps) {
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
            writesEnabled={writesEnabled}
            onReadingAdded={onReadingAdded}
          />
        ))}
      </div>
    </section>
  );
}
