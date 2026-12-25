import type { Point } from '../api/types';
import { formatTime } from '../shared/format';
import { linearScale, linePath, roundTicks, splitAtGaps, timeTicks, type Range, type Scale } from './chartScale';
import './ChartDrawing.scss';

export type Reading = Point & { time: number };
export type Hours = 1 | 6 | 24;


// Sizes are in pixels. The temperature is on top, the airflow is below it on the same time axis.
const LEFT = 40;
const RIGHT = 20;
const TEMPERATURE: Range = [212, 28]; // bottom and top
const AIRFLOW: Range = [320, 262];
const HEIGHT = 348;
const NARROW = 520;

const minutesPerTick: Record<Hours, number> = { 1: 10, 6: 60, 24: 180 };

/** The part of the drawing that the time axis covers, for a drawing of this width. */
export const timeAxis = (width: number): Range => [LEFT, width - RIGHT];

interface Props {
  readings: Reading[];
  timeRange: Range;
  hours: Hours;
  width: number;
  /** The reading under the cursor. */
  chosen: Reading;
}

export function ChartDrawing({ readings, timeRange, hours, width, chosen }: Props) {
  const temperatureTicks = roundTicks(
    readings.flatMap((reading) => [reading.zoneTemp, reading.heatSetpoint, reading.coolSetpoint]),
    5,
  );
  const airflowTicks = roundTicks([0, ...readings.map((reading) => reading.airflow)], 2);

  const x = linearScale(timeRange, timeAxis(width));
  const yTemperature = linearScale([temperatureTicks[0]!, temperatureTicks.at(-1)!], TEMPERATURE);
  const yAirflow = linearScale([airflowTicks[0]!, airflowTicks.at(-1)!], AIRFLOW);


  return (
    <svg className="chart-drawing" width={width} height={HEIGHT} aria-hidden="true">
      <Axis title="Temperature in °C" ticks={temperatureTicks} y={yTemperature} width={width} />
      <Axis title="Airflow in L/s" ticks={airflowTicks} y={yAirflow} width={width} />
      {timeTicks(timeRange, minutesPerTick[hours] * (width < NARROW ? 2 : 1)).map((tick) => (
        <text key={tick} className="chart-drawing__time" x={x(tick)} y={HEIGHT - 6}>
          {formatTime(tick)}
        </text>
      ))}

      {splitAtGaps(readings).map((part) => {
        const line = (y: Scale, value: (reading: Reading) => number) =>
          part.map((reading): [number, number] => [x(reading.time), y(value(reading))]);
        const cool = line(yTemperature, (reading) => reading.coolSetpoint);
        const heat = line(yTemperature, (reading) => reading.heatSetpoint);
        const air = line(yAirflow, (reading) => reading.airflow);
        const ground = line(yAirflow, () => 0);
        return (
          <g key={part[0]?.time}>
            <path className="chart-drawing__setpoint" d={linePath([...cool, ...heat.toReversed()])} />
            <path className="chart-drawing__limit" d={linePath(cool) + linePath(heat)} />
            <path className="chart-drawing__temperature" d={linePath(line(yTemperature, (reading) => reading.zoneTemp))} />
            <path className="chart-drawing__airflow-area" d={linePath([...air, ...ground.toReversed()])} />
            <path className="chart-drawing__airflow" d={linePath(air)} />
          </g>
        );
      })}

      <g transform={`translate(${x(chosen.time)})`}>
        <line className="chart-drawing__cursor" y1={TEMPERATURE[1]} y2={AIRFLOW[0]} />
        <circle className="chart-drawing__dot" cy={yTemperature(chosen.zoneTemp)} r="4.5" />
        <circle className="chart-drawing__dot chart-drawing__dot--airflow" cy={yAirflow(chosen.airflow)} r="4.5" />
      </g>
    </svg>
  );
}

function Axis({ title, ticks, y, width }: { title: string; ticks: number[]; y: Scale; width: number }) {
  const [start, end] = timeAxis(width);
  return (
    <>
      <text className="chart-drawing__title" x="0" y={y(ticks.at(-1)!) - 14}>
        {title}
      </text>
      {ticks.map((tick) => (
        <g key={tick} transform={`translate(0 ${y(tick)})`}>
          <line className="chart-drawing__grid" x1={start} x2={end} />
          <text className="chart-drawing__value" x={start - 8} y="4">
            {Number(tick.toFixed(1))}
          </text>
        </g>
      ))}
    </>
  );
}
