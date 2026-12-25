import { describe, expect, it } from 'vitest';
import { linearScale, linePath, nearestIndex, roundTicks, splitAtGaps, timeTicks } from './chartScale';

describe('linearScale', () => {
  it('maps values to pixels', () => {
    const scale = linearScale([20, 24], [0, 200]);
    expect([20, 21, 24].map(scale)).toEqual([0, 50, 200]);
  });

  it('can point upwards, as pixels count from the top', () => {
    const scale = linearScale([20, 24], [200, 0]);
    expect([20, 21, 24].map(scale)).toEqual([200, 150, 0]);
  });
});

describe('roundTicks', () => {
  it.each([
    { values: [20.3, 24.6], steps: 5, ticks: [20, 21, 22, 23, 24, 25] },
    { values: [18.2, 27.9], steps: 5, ticks: [18, 20, 22, 24, 26, 28] },
    { values: [0, 230], steps: 2, ticks: [0, 200, 400] },
    { values: [0, 0], steps: 2, ticks: [0, 0.1] },
  ])('encloses $values with $ticks', ({ values, steps, ticks }) => {
    expect(roundTicks(values, steps)).toEqual(ticks);
  });
});

describe('timeTicks', () => {
  it('uses full times inside the range', () => {
    const range: [number, number] = [Date.parse('2026-03-02T09:47:00Z'), Date.parse('2026-03-02T12:10:00Z')];
    const ticks = timeTicks(range, 60).map((tick) => new Date(tick).toISOString().slice(11, 16));
    expect(ticks).toEqual(['10:00', '11:00', '12:00']);
  });
});

describe('splitAtGaps', () => {
  const partsOf = (times: number[]) =>
    splitAtGaps(times.map((time) => ({ time }))).map((part) => part.map((point) => point.time));

  it('starts a new part where readings are missing', () => {
    expect(partsOf([0, 10, 20, 90, 100])).toEqual([
      [0, 10, 20],
      [90, 100],
    ]);
  });

  it('knows from the series itself how far readings are apart', () => {
    expect(partsOf([0, 900, 1800, 2700])).toHaveLength(1);
    expect(partsOf([500])).toEqual([[500]]);
  });
});

describe('linePath', () => {
  it('goes from point to point', () => {
    expect(linePath([[0, 1], [2.34, 5]])).toBe('M0.0,1.0L0.0,1.0 2.3,5.0');
  });
});

describe('nearestIndex', () => {
  it.each([
    [-50, 0],
    [14, 1],
    [16, 2],
    [500, 2],
  ])('finds the reading closest to %s', (time, index) => {
    expect(nearestIndex([0, 10, 20], time)).toBe(index);
  });
});
