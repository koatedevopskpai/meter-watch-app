import type { PropertySummary } from '../api';

interface PropertyListProps {
  properties: PropertySummary[];
  selectedId: string | null;
  onSelect: (propertyId: string) => void;
}

export function PropertyList({ properties, selectedId, onSelect }: PropertyListProps) {
  if (properties.length === 0) {
    return <p className="muted">No properties yet.</p>;
  }

  return (
    <ul className="property-list">
      {properties.map((property) => {
        const active = property.id === selectedId;

        return (
          <li key={property.id}>
            <button
              type="button"
              className={active ? 'property-item is-active' : 'property-item'}
              aria-current={active ? 'true' : undefined}
              onClick={() => onSelect(property.id)}
            >
              <span className="property-name">{property.name}</span>
              <span className="property-meta">
                {property.postcode ?? property.addressLine1}
              </span>
              <span className="property-count">
                {property.meterCount} {property.meterCount === 1 ? 'meter' : 'meters'}
              </span>
            </button>
          </li>
        );
      })}
    </ul>
  );
}
