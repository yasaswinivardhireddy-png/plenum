export type Range = [low: number, high: number];
export type Scale = (value: number) => number;

/** Maps a range of values to a range of pixels. */
export function linearScale([low, high]: Range, [start, end]: Range): Scale {
  const pixelsPerUnit = (end - start) / (high - low);
  return (value) => start + (value - low) * pixelsPerUnit;
}

/** Evenly spaced round numbers (steps of 1, 2, 5, 10, ...) that enclose all values. */
export function roundTicks(values: number[], maxSteps: number): number[] {
  const low = Math.min(...values);
  const high = Math.max(...values);
  const smallestStep = Math.max((high - low) / maxSteps, 0.1);
  const magnitude = 10 ** Math.floor(Math.log10(smallestStep));
  const step = magnitude * ([1, 2, 5].find((factor) => factor * magnitude >= smallestStep) ?? 10);

  const first = Math.floor(low / step);
  const last = Math.max(Math.ceil(high / step), first + 1);
  return Array.from({ length: last - first + 1 }, (_, index) => (first + index) * step);
}

/** Full local times between `from` and `to`, for example every whole hour. */
export function timeTicks([from, to]: Range, stepMinutes: number): number[] {
  const ticks: number[] = [];
  const tick = new Date(from);
  tick.setHours(0, 0, 0, 0);
  while (tick.getTime() <= to) {
    if (tick.getTime() >= from) ticks.push(tick.getTime());
    tick.setMinutes(tick.getMinutes() + stepMinutes);
  }
  return ticks;
}

/**
 * Splits a series where readings are missing, so that the chart shows a gap instead of a made-up line. Readings are
 * missing where the distance is more than three times the usual (median) distance.
 */
export function splitAtGaps<T extends { time: number }>(series: T[]): T[][] {
  const distances = series.slice(1).map((point, index) => point.time - series[index]!.time);
  const usual = distances.toSorted((a, b) => a - b)[Math.floor(distances.length / 2)] ?? 0;

  const parts: T[][] = [];
  series.forEach((point, index) => {
    if (index === 0 || distances[index - 1]! > 3 * usual) parts.push([]);
    parts.at(-1)!.push(point);
  });
  return parts;
}

/** The first point is there twice: a line with a round end then shows a single reading as a dot. */
export function linePath(coordinates: [x: number, y: number][]): string {
  const points = coordinates.map(([x, y]) => `${x.toFixed(1)},${y.toFixed(1)}`);
  return `M${points[0]}L${points.join(' ')}`;
}

/** The index of the time that is closest to `time`. */
export function nearestIndex(times: number[], time: number): number {
  let nearest = 0;
  times.forEach((candidate, index) => {
    if (Math.abs(candidate - time) < Math.abs((times[nearest] ?? 0) - time)) nearest = index;
  });
  return nearest;
}
