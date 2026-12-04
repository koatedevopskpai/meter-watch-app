import { useState, type FormEvent } from 'react';
import { ApiError, api, type MeterSummary, type ReadingPreview } from '../api';
import { formatDate, formatReadingValue } from '../lib/format';

interface AddReadingFormProps {
  meter: MeterSummary;
  onAdded: () => void;
}

export function AddReadingForm({ meter, onAdded }: AddReadingFormProps) {
  const [readingDate, setReadingDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [value, setValue] = useState('');
  const [preview, setPreview] = useState<ReadingPreview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [confirming, setConfirming] = useState(false);

  async function handlePreview(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    const parsed = Number(value);
    if (!Number.isFinite(parsed) || parsed <= 0) {
      setError('Enter a value greater than zero.');
      return;
    }

    setSubmitting(true);
    try {
      const result = await api.previewReading(meter.id, { readingDate, value: parsed });
      if (!result.valid) {
        setPreview(null);
        setError(result.errors.join(' ') || 'The reading could not be previewed.');
        return;
      }

      setPreview(result);
    } catch (caught) {
      setError(
        caught instanceof ApiError
          ? (caught.detail ?? caught.message)
          : 'Could not preview the reading. Check the API is running.',
      );
    } finally {
      setSubmitting(false);
    }
  }

  async function handleConfirm() {
    if (!preview?.confirmationToken) {
      return;
    }

    setError(null);
    setConfirming(true);
    try {
      await api.recordReading(meter.id, preview.confirmationToken);
      setValue('');
      setPreview(null);
      onAdded();
    } catch (caught) {
      setError(
        caught instanceof ApiError
          ? (caught.detail ?? caught.message)
          : 'Could not save the reading. The confirmation may have expired.',
      );
    } finally {
      setConfirming(false);
    }
  }

  return (
    <div className="reading-form">
      <form onSubmit={handlePreview}>
        <div className="reading-form-fields">
          <label>
            <span>Reading date</span>
            <input
              type="date"
              value={readingDate}
              max={new Date().toISOString().slice(0, 10)}
              onChange={(event) => setReadingDate(event.target.value)}
              required
              disabled={preview !== null}
            />
          </label>
          <label>
            <span>Value ({meter.unit})</span>
            <input
              type="number"
              inputMode="decimal"
              min="0.001"
              step="0.001"
              placeholder="0.000"
              value={value}
              onChange={(event) => setValue(event.target.value)}
              required
              disabled={preview !== null}
            />
          </label>
        </div>

        {error && (
          <p className="form-error" role="alert">
            {error}
          </p>
        )}

        {!preview && (
          <div className="reading-form-actions">
            <button type="submit" className="button-primary" disabled={submitting}>
              {submitting ? 'Checking…' : 'Preview reading'}
            </button>
            <span className="muted small">The preview issues a short-lived token; nothing is written yet.</span>
          </div>
        )}
      </form>

      {preview && (
        <div className="reading-preview" role="group" aria-label="Confirm reading">
          <h4>Confirm {preview.meter?.serialNumber ?? meter.serialNumber}</h4>
          <dl>
            <div>
              <dt>Date</dt>
              <dd>{formatDate(preview.readingDate)}</dd>
            </div>
            <div>
              <dt>Value</dt>
              <dd>
                {formatReadingValue(preview.value)} {meter.unit}
              </dd>
            </div>
            <div>
              <dt>Previous</dt>
              <dd>
                {preview.previousReading === null
                  ? 'No earlier reading'
                  : `${preview.previousReading.toLocaleString()} ${meter.unit}`}
              </dd>
            </div>
            <div>
              <dt>Projected change</dt>
              <dd>
                {preview.projectedChangePercent === null
                  ? 'Not available'
                  : `${preview.projectedChangePercent > 0 ? '+' : ''}${preview.projectedChangePercent}%`}
              </dd>
            </div>
          </dl>
          <p className="muted small">
            Token expires{' '}
            {preview.expiresAt ? new Date(preview.expiresAt).toLocaleTimeString() : 'shortly'}. The
            token is bound to these exact values.
          </p>
          <div className="reading-form-actions">
            <button
              type="button"
              className="button-primary"
              onClick={handleConfirm}
              disabled={confirming}
            >
              {confirming ? 'Saving…' : 'Confirm reading'}
            </button>
            <button
              type="button"
              className="link-button"
              onClick={() => {
                setPreview(null);
                setError(null);
              }}
              disabled={confirming}
            >
              Cancel
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
