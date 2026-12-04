import { describe, expect, it } from 'vitest';
import {
  formatDate,
  formatPercent,
  formatReadingValue,
  formatValue,
  percentChange,
} from './format';

describe('format helpers', () => {
  it('formats ISO dates without timezone drift', () => {
    expect(formatDate('2026-11-01')).toBe('1 Nov 2026');
  });

  it('formats values with thousands separators and one decimal', () => {
    expect(formatValue(4200.54)).toBe('4,200.5');
  });

  it('keeps up to three decimals for a signed reading value', () => {
    expect(formatReadingValue(100.123)).toBe('100.123');
  });

  it('computes and formats percentage change', () => {
    expect(percentChange(120, 100)).toBeCloseTo(20);
    expect(formatPercent(20)).toBe('+20.0%');
    expect(formatPercent(-3.25)).toBe('-3.3%');
  });

  it('returns null when there is no previous value', () => {
    expect(percentChange(120, null)).toBeNull();
    expect(percentChange(null, 100)).toBeNull();
    expect(percentChange(120, 0)).toBeNull();
  });
});
