import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, api, type MeterSummary, type ReadingPreview } from '../api';
import { AddReadingForm } from './AddReadingForm';

const meter: MeterSummary = {
  id: 'meter-1',
  serialNumber: 'E-1003',
  utilityType: 'Electricity',
  unit: 'kWh',
  installedOn: '2024-02-01',
  latestReading: 1880,
  latestReadingDate: '2026-11-01',
  previousReading: 1917.6,
  previousReadingDate: '2026-10-01',
};

const preview: ReadingPreview = {
  valid: true,
  errors: [],
  meter: {
    id: 'meter-1',
    serialNumber: 'E-1003',
    unit: 'kWh',
    propertyId: 'property-3',
    propertyName: 'Elm House',
  },
  duplicate: false,
  readingDate: '2026-11-01',
  value: 50,
  previousReading: 1880,
  baselineAverage: 1917.6,
  projectedChangePercent: 2.7,
  proposalId: 'proposal-1',
  confirmationToken: 'token-1',
  expiresAt: '2026-12-04T14:30:00Z',
};

function renderForm(onAdded = vi.fn()) {
  render(<AddReadingForm meter={meter} onAdded={onAdded} />);
  return onAdded;
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('AddReadingForm', () => {
  it('rejects a non-positive value before calling the API', () => {
    const previewSpy = vi.spyOn(api, 'previewReading');
    renderForm();

    fireEvent.change(screen.getByLabelText(/value/i), { target: { value: '0' } });
    const form = screen.getByRole('button', { name: 'Preview reading' }).closest('form');
    expect(form).not.toBeNull();
    fireEvent.submit(form!);

    expect(screen.getByRole('alert')).toHaveTextContent(/greater than zero/i);
    expect(previewSpy).not.toHaveBeenCalled();
  });

  it('previews, then confirms the exact token and reports the add', async () => {
    const previewSpy = vi.spyOn(api, 'previewReading').mockResolvedValue(preview);
    const recordSpy = vi.spyOn(api, 'recordReading').mockResolvedValue({
      reading: {
        id: 'reading-1',
        readingDate: '2026-12-04',
        value: 50,
        source: 'Manual',
        recordedAt: '2026-12-04T14:00:00Z',
      },
      auditId: 'audit-1',
      idempotentReplay: false,
    });
    const onAdded = renderForm();

    fireEvent.change(screen.getByLabelText(/value/i), { target: { value: '50' } });
    fireEvent.click(screen.getByRole('button', { name: 'Preview reading' }));

    expect(await screen.findByRole('group', { name: 'Confirm reading' })).toBeInTheDocument();
    expect(screen.getByText(/confirm e-1003/i)).toBeInTheDocument();
    expect(screen.getByText('1 Nov 2026')).toBeInTheDocument();
    expect(screen.getByText('50 kWh')).toBeInTheDocument();
    expect(previewSpy).toHaveBeenCalledWith('meter-1', {
      readingDate: expect.any(String),
      value: 50,
    });

    fireEvent.click(screen.getByRole('button', { name: 'Confirm reading' }));

    await waitFor(() => expect(recordSpy).toHaveBeenCalledWith('meter-1', 'token-1'));
    expect(onAdded).toHaveBeenCalledTimes(1);
  });

  it('shows the preview values, not the form inputs, on the confirm screen', async () => {
    vi.spyOn(api, 'previewReading').mockResolvedValue({
      ...preview,
      readingDate: '2026-11-30',
      value: 49.5,
    });
    renderForm();

    fireEvent.change(screen.getByLabelText(/value/i), { target: { value: '50' } });
    fireEvent.click(screen.getByRole('button', { name: 'Preview reading' }));

    expect(await screen.findByRole('group', { name: 'Confirm reading' })).toBeInTheDocument();
    expect(screen.getByText('30 Nov 2026')).toBeInTheDocument();
    expect(screen.getByText('49.5 kWh')).toBeInTheDocument();
    expect(screen.queryByText('50 kWh')).toBeNull();
  });

  it('shows server validation errors and does not issue a token', async () => {
    vi.spyOn(api, 'previewReading').mockResolvedValue({
      ...preview,
      valid: false,
      confirmationToken: null,
      errors: ['A reading already exists for that date.'],
    });
    renderForm();

    fireEvent.change(screen.getByLabelText(/value/i), { target: { value: '50' } });
    fireEvent.click(screen.getByRole('button', { name: 'Preview reading' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/already exists/i);
    expect(screen.queryByRole('group', { name: 'Confirm reading' })).toBeNull();
  });

  it('surfaces the API detail when the preview fails', async () => {
    vi.spyOn(api, 'previewReading').mockRejectedValue(
      new ApiError('Request failed with status 409', 409, 'Duplicate period.'),
    );
    renderForm();

    fireEvent.change(screen.getByLabelText(/value/i), { target: { value: '50' } });
    fireEvent.click(screen.getByRole('button', { name: 'Preview reading' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Duplicate period.');
  });
});
