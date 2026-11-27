import { useState, type FormEvent } from 'react';
import { ApiError, api, type MeterSummary } from '../api';

interface AddReadingFormProps {
  meter: MeterSummary;
  onAdded: () => void;
}

export function AddReadingForm({ meter, onAdded }: AddReadingFormProps) {
  const [readingDate, setReadingDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [value, setValue] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    const parsed = Number(value);
    if (!Number.isFinite(parsed) || parsed <= 0) {
      setError('Enter a value greater than zero.');
      return;
    }

    setSubmitting(true);
    try {
      await api.addReading(meter.id, { readingDate, value: parsed });
      setValue('');
      onAdded();
    } catch (caught) {
      setError(
        caught instanceof ApiError
          ? (caught.detail ?? caught.message)
          : 'Could not save the reading. Check the API is running.',
      );
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form className="reading-form" onSubmit={handleSubmit}>
      <div className="reading-form-fields">
        <label>
          <span>Reading date</span>
          <input
            type="date"
            value={readingDate}
            max={new Date().toISOString().slice(0, 10)}
            onChange={(event) => setReadingDate(event.target.value)}
            required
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
          />
        </label>
      </div>

      {error && (
        <p className="form-error" role="alert">
          {error}
        </p>
      )}

      <div className="reading-form-actions">
        <button type="submit" className="button-primary" disabled={submitting}>
          {submitting ? 'Saving…' : 'Save reading'}
        </button>
        <span className="muted small">Writes are local to this demo environment.</span>
      </div>
    </form>
  );
}
