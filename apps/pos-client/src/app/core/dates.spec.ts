import { describe, expect, it } from 'vitest';
import { formatDateTime, formatTime } from './dates';

describe('formatTime', () => {
  it('usa formato de 12 horas', () => {
    const at = new Date(2026, 10, 21, 15, 45);

    const label = formatTime(at);

    expect(label).toContain('3:45');
    expect(label).toMatch(/p\.?\s?m\.?/i);
    expect(label).not.toContain('15:45');
  });

  it('deja la medianoche como 12', () => {
    const at = new Date(2026, 10, 21, 0, 5);

    const label = formatTime(at);

    expect(label).toContain('12:05');
    expect(label).toMatch(/a\.?\s?m\.?/i);
  });
});

describe('formatDateTime', () => {
  it('incluye fecha y hora en 12 horas', () => {
    const label = formatDateTime(new Date(2026, 10, 21, 9, 30), {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });

    expect(label).toContain('09:30');
    expect(label).toMatch(/a\.?\s?m\.?/i);
    expect(label).not.toContain('21:30');
  });
});
