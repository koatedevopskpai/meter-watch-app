import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { Anomaly, MeterSummary } from '../api';
import { MeterCard } from './MeterCard';

const meter: MeterSummary = {
  id: 'meter-1',
  serialNumber: 'E-1001',
  utilityType: 'Electricity',
  unit: 'kWh',
  installedOn: '2023-04-01',
  latestReading: 5628,
  latestReadingDate: '2026-11-01',
  previousReading: 4284,
  previousReadingDate: '2026-10-01',
};

const anomaly: Anomaly = {
  meterId: 'meter-1',
  serialNumber: 'E-1001',
  propertyId: 'property-1',
  propertyName: 'Northgate Court',
  utilityType: 'Electricity',
  unit: 'kWh',
  readingDate: '2026-11-01',
  latestValue: 5628,
  baselineAverage: 4298,
  changePercent: 30.9,
  baselineSampleCount: 3,
};

describe('MeterCard', () => {
  it('highlights the same signal the anomaly list uses', () => {
    const { container } = render(
      <MeterCard meter={meter} anomaly={anomaly} writesEnabled={false} onReadingAdded={() => undefined} />,
    );

    expect(screen.getByText('+30.9% vs 3-period avg')).toBeInTheDocument();
    expect(container.querySelector('.meter-delta.is-high')).not.toBeNull();
  });

  it('does not highlight a meter that is not in the anomaly list', () => {
    const { container } = render(
      <MeterCard meter={meter} writesEnabled={false} onReadingAdded={() => undefined} />,
    );

    expect(screen.getByText('No anomaly this period')).toBeInTheDocument();
    expect(container.querySelector('.meter-delta.is-high')).toBeNull();
  });

  it('says so when a meter has no baseline to compare against', () => {
    const firstReading = { ...meter, previousReading: null, previousReadingDate: null };
    const { container } = render(
      <MeterCard meter={firstReading} writesEnabled={false} onReadingAdded={() => undefined} />,
    );

    expect(screen.getByText('First reading, no baseline yet')).toBeInTheDocument();
    expect(screen.queryByText('No anomaly this period')).toBeNull();
    expect(container.querySelector('.meter-delta.is-high')).toBeNull();
  });

  it('only offers the write form when writes are enabled', () => {
    const { rerender } = render(
      <MeterCard meter={meter} writesEnabled={false} onReadingAdded={() => undefined} />,
    );

    expect(screen.queryByRole('button', { name: 'Add reading' })).toBeNull();

    rerender(
      <MeterCard meter={meter} writesEnabled onReadingAdded={() => undefined} />,
    );

    expect(screen.getByRole('button', { name: 'Add reading' })).toBeInTheDocument();
  });
});
