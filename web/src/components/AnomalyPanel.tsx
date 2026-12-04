import type { Anomaly } from '../api';
import { formatDate, formatPercent, formatValue } from '../lib/format';

interface AnomalyPanelProps {
  anomalies: Anomaly[];
  thresholdPercent: number;
  onSelectProperty: (propertyId: string) => void;
}

export function AnomalyPanel({ anomalies, thresholdPercent, onSelectProperty }: AnomalyPanelProps) {
  if (anomalies.length === 0) {
    return (
      <section className="anomaly-panel anomaly-clear" aria-label="Anomaly summary">
        <div>
          <p className="eyebrow">Anomaly watch</p>
          <h2>Nothing unusual this period</h2>
          <p className="muted">
            No meter is more than {thresholdPercent}% above its trailing three-period average.
          </p>
        </div>
        <span className="anomaly-clear-mark" aria-hidden="true">
          OK
        </span>
      </section>
    );
  }

  return (
    <section className="anomaly-panel" aria-label="Anomaly summary">
      <header className="anomaly-head">
        <div>
          <p className="eyebrow">Anomaly watch</p>
          <h2>
            {anomalies.length} {anomalies.length === 1 ? 'meter needs' : 'meters need'} a look
          </h2>
        </div>
        <span className="anomaly-rule">
          Threshold +{thresholdPercent}% vs 3-period average
        </span>
      </header>

      <ul className="anomaly-list">
        {anomalies.map((anomaly) => (
          <li key={anomaly.meterId}>
            <button
              type="button"
              className="anomaly-row"
              onClick={() => onSelectProperty(anomaly.propertyId)}
            >
              <span className="anomaly-change">{formatPercent(anomaly.changePercent)}</span>
              <span className="anomaly-body">
                <strong>{anomaly.propertyName}</strong>
                <span>
                  {anomaly.serialNumber} · {anomaly.utilityType} ·{' '}
                  {formatValue(anomaly.latestValue)} {anomaly.unit} against{' '}
                  {formatValue(anomaly.baselineAverage)} baseline
                </span>
              </span>
              <span className="anomaly-date">{formatDate(anomaly.readingDate)}</span>
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}
