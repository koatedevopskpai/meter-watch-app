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
  it('shows a clear state at the configured threshold', () => {
    render(
      <AnomalyPanel anomalies={[]} thresholdPercent={25} onSelectProperty={() => undefined} />,
    );

    expect(screen.getByText(/nothing unusual this period/i)).toBeInTheDocument();
    expect(screen.getByText(/no meter is more than 25%/i)).toBeInTheDocument();
  });

  it('renders a flagged meter and selects its property', () => {
    const onSelectProperty = vi.fn();

    render(
      <AnomalyPanel
        anomalies={[anomaly]}
        thresholdPercent={20}
        onSelectProperty={onSelectProperty}
      />,
    );

    expect(screen.getByText('+30.5%')).toBeInTheDocument();
    expect(screen.getByText('Northgate Court')).toBeInTheDocument();
    expect(screen.getByText(/threshold \+20% vs 3-period average/i)).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /northgate court/i }));

    expect(onSelectProperty).toHaveBeenCalledWith('property-1');
  });
});
