import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { Anomaly } from '../api';
import { AnomalyPanel } from './AnomalyPanel';

const anomaly: Anomaly = {
  meterId: 'meter-1',
  serialNumber: 'E-1001',
  propertyId: 'property-1',
  propertyName: 'Northgate Court',
  utilityType: 'Electricity',
  unit: 'kWh',
  readingDate: '2026-11-01',
  latestValue: 5628,
  baselineAverage: 4312.4,
  changePercent: 30.5,
  baselineSampleCount: 3,
};

describe('AnomalyPanel', () => {
  it('shows a clear state when nothing is flagged', () => {
    render(<AnomalyPanel anomalies={[]} onSelectProperty={() => undefined} />);

    expect(screen.getByText(/nothing unusual this period/i)).toBeInTheDocument();
    expect(screen.getByText(/no meter is more than 20%/i)).toBeInTheDocument();
  });

  it('renders a flagged meter and selects its property', () => {
    const onSelectProperty = vi.fn();

    render(<AnomalyPanel anomalies={[anomaly]} onSelectProperty={onSelectProperty} />);

    expect(screen.getByText('+30.5%')).toBeInTheDocument();
    expect(screen.getByText('Northgate Court')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /northgate court/i }));

    expect(onSelectProperty).toHaveBeenCalledWith('property-1');
  });
});
