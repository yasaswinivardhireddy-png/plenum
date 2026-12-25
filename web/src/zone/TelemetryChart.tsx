import { useLayoutEffect, useRef, useState, type KeyboardEvent, type PointerEvent, type RefObject } from 'react';
import type { Point } from '../api/types';
import { formatAirflow, formatDateTime, formatRange, formatTemperature, formatTime } from '../shared/format';
import { ChartDrawing, timeAxis, type Hours } from './ChartDrawing';
import { linearScale, nearestIndex, type Range } from './chartScale';
import './TelemetryChart.scss';

interface Props {
  /** At least one reading, oldest first. */
  points: Point[];
  hours: Hours;
  /** The end of the time axis in milliseconds. The readings stop earlier when the controller is offline. */
  end: number;
}

/** The readings as a chart. The mouse, a finger or the arrow keys choose the reading that is shown as text above it. */
export function TelemetryChart({ points, hours, end }: Props) {
  const plotRef = useRef<HTMLDivElement>(null);
  const width = useWidth(plotRef);
  // Null shows the latest reading. A time is kept instead of an index, because new readings move the index.
  const [chosenTime, setChosenTime] = useState<number | null>(null);

  const readings = points.map((point) => ({ ...point, time: Date.parse(point.at) }));
  const times = readings.map((reading) => reading.time);
  const last = readings.length - 1;
  const index = chosenTime === null ? last : nearestIndex(times, chosenTime);
  const chosen = readings[index]!;
  const timeRange: Range = [end - hours * 3_600_000, end];

  function handlePointer({ clientX, currentTarget }: PointerEvent) {
    const pixels = clientX - currentTarget.getBoundingClientRect().left;
    const time = linearScale(timeAxis(width), timeRange)(pixels);
    setChosenTime(times[nearestIndex(times, time)]!);
  }

  function handleKey(event: KeyboardEvent) {
    const targets: Partial<Record<string, number>> = {
      ArrowLeft: index - 1,
      ArrowDown: index - 1,
      ArrowRight: index + 1,
      ArrowUp: index + 1,
      PageDown: index - 10,
      PageUp: index + 10,
      Home: 0,
      End: last,
    };
    const target = targets[event.key];
    if (target === undefined) return;
    event.preventDefault();
    setChosenTime(times[Math.min(Math.max(target, 0), last)]!);
  }

  const time = hours === 24 ? formatDateTime(chosen.time) : formatTime(chosen.time);
  const temperature = formatTemperature(chosen.zoneTemp);
  const range = formatRange(chosen.heatSetpoint, chosen.coolSetpoint);
  const airflow = formatAirflow(chosen.airflow);

  return (
    <>
      <dl className="chart-reading numeric">
        <div>
          <dt>{chosenTime === null ? 'Latest' : 'Time'}</dt>
          <dd>{time}</dd>
        </div>
        <div className="chart-reading__temperature">
          <dt>Temperature</dt>
          <dd>{temperature}</dd>
        </div>
        <div className="chart-reading__setpoint">
          <dt>Setpoint range</dt>
          <dd>{range}</dd>
        </div>
        <div className="chart-reading__airflow">
          <dt>Airflow</dt>
          <dd>{airflow}</dd>
        </div>
      </dl>

      {/* As a slider, screen readers read out the new value after every arrow key. */}
      <div
        ref={plotRef}
        className="chart-plot"
        role="slider"
        tabIndex={0}
        aria-label={`Temperature and airflow, last ${hours} h`}
        aria-valuemin={0}
        aria-valuemax={last}
        aria-valuenow={index}
        aria-valuetext={`${time}, temperature ${temperature}, setpoint range ${range}, airflow ${airflow}`}
        onKeyDown={handleKey}
        onBlur={() => setChosenTime(null)}
        onPointerDown={handlePointer}
        onPointerMove={handlePointer}
        onPointerLeave={({ pointerType }) => {
          if (pointerType === 'mouse') setChosenTime(null);
        }}
      >
        <ChartDrawing readings={readings} timeRange={timeRange} hours={hours} width={width} chosen={chosen} />
      </div>
    </>
  );
}

/** The width of an element. The chart is drawn at its real size, so that its text stays readable on a phone. */
function useWidth(ref: RefObject<HTMLElement | null>) {
  const [width, setWidth] = useState(800);
  useLayoutEffect(() => {
    if (!ref.current) return;
    const observer = new ResizeObserver(([entry]) => {
      if (entry) setWidth(Math.floor(entry.contentRect.width));
    });
    observer.observe(ref.current);
    return () => observer.disconnect();
  }, [ref]);
  return width;
}
