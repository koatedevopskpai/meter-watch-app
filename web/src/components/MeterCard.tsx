import { useState } from 'react';
import { api, type Anomaly, type MeterSummary, type Reading } from '../api';
import { formatDate, formatPercent, formatValue } from '../lib/format';
import { AddReadingForm } from './AddReadingForm';
import { UtilityBadge } from './UtilityBadge';

interface MeterCardProps {
  meter: MeterSummary;
  anomaly?: Anomaly;
  writesEnabled: boolean;
  onReadingAdded: () => void;
}

export function MeterCard({ meter, anomaly, writesEnabled, onReadingAdded }: MeterCardProps) {
  const [readings, setReadings] = useState<Reading[] | null>(null);
  const [showReadings, setShowReadings] = useState(false);
  const [showForm, setShowForm] = useState(false);
  const [loadingReadings, setLoadingReadings] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);

  async function toggleReadings() {
    if (showReadings) {
      setShowReadings(false);
      return;
    }

    setShowReadings(true);

    if (readings !== null) {
      return;
    }

    setLoadingReadings(true);
    setLoadError(null);

    try {
      setReadings(await api.readings(meter.id));
    } catch {
      setLoadError('Could not load readings for this meter.');
    } finally {
      setLoadingReadings(false);
    }
  }

  function handleAdded() {
    setShowForm(false);
    setShowReadings(false);
    setReadings(null);
    onReadingAdded();
  }

  return (
    <article className="meter-card">
      <header className="meter-head">
        <UtilityBadge type={meter.utilityType} />
        <div className="meter-identity">
          <h3>{meter.utilityType}</h3>
          <p>
            {meter.serialNumber} · {meter.unit}
          </p>
        </div>
        <span className="meter-installed">Since {formatDate(meter.installedOn)}</span>
      </header>

      <div className="meter-reading">
        {meter.latestReading === null ? (
          <p className="muted">No readings recorded yet.</p>
        ) : (
          <>
            <span className="meter-value">
              {formatValue(meter.latestReading)}
              <small>{meter.unit}</small>
            </span>
            <span className={anomaly ? 'meter-delta is-high' : 'meter-delta'}>
              {anomaly
                ? `${formatPercent(anomaly.changePercent)} vs 3-period avg`
                : meter.previousReading === null
                  ? 'First reading, no baseline yet'
                  : 'No anomaly this period'}
            </span>
            <span className="meter-date">
              Reading {meter.latestReadingDate ? formatDate(meter.latestReadingDate) : 'date unknown'}
            </span>
          </>
        )}
      </div>

      <div className="meter-actions">
        <button
          type="button"
          className="link-button"
          aria-expanded={showReadings}
          onClick={toggleReadings}
        >
          {showReadings ? 'Hide readings' : 'View readings'}
        </button>

        {writesEnabled && (
          <button
            type="button"
            className="link-button"
            aria-expanded={showForm}
            onClick={() => setShowForm((current) => !current)}
          >
            {showForm ? 'Cancel' : 'Add reading'}
          </button>
        )}
      </div>

      {loadError && (
        <p className="form-error" role="alert">
          {loadError}
        </p>
      )}

      {showReadings && (
        <div className="readings">
          {loadingReadings && <p className="muted small">Loading readings…</p>}
          {readings && readings.length === 0 && <p className="muted small">No readings yet.</p>}
          {readings && readings.length > 0 && (
            <table className="readings-table">
              <caption className="sr-only">Recent readings for {meter.serialNumber}</caption>
              <thead>
                <tr>
                  <th scope="col">Period</th>
                  <th scope="col">Value</th>
                  <th scope="col">Source</th>
                </tr>
              </thead>
              <tbody>
                {readings.map((reading) => (
                  <tr key={reading.id}>
                    <td>{formatDate(reading.readingDate)}</td>
                    <td className="numeric">
                      {formatValue(reading.value)} {meter.unit}
                    </td>
                    <td>{reading.source}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}

      {showForm && <AddReadingForm meter={meter} onAdded={handleAdded} />}
    </article>
  );
}
