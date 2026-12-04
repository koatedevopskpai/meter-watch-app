import type { UtilityType } from '../api';

export function formatDate(isoDate: string): string {
  const date = new Date(`${isoDate}T00:00:00Z`);
  return new Intl.DateTimeFormat('en-GB', {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    timeZone: 'UTC',
  }).format(date);
}

export function formatValue(value: number): string {
  return new Intl.NumberFormat('en-GB', { maximumFractionDigits: 1 }).format(value);
}

export function formatReadingValue(value: number): string {
  return new Intl.NumberFormat('en-GB', { maximumFractionDigits: 3 }).format(value);
}

export function percentChange(latest: number | null, previous: number | null): number | null {
  if (latest === null || previous === null || previous === 0) {
    return null;
  }

  return ((latest - previous) / previous) * 100;
}

export function formatPercent(value: number): string {
  const sign = value > 0 ? '+' : '';
  return `${sign}${value.toFixed(1)}%`;
}

export const utilityLetters: Record<UtilityType, string> = {
  Electricity: 'E',
  Gas: 'G',
  Water: 'W',
};
