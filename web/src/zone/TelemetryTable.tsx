import type { Point } from '../api/types';
import { formatAirflow, formatDateTime, formatRange, formatTemperature } from '../shared/format';

/** The same readings as in the chart, newest first. */
export function TelemetryTable({ points }: { points: Point[] }) {
  return (
    <div className="telemetry__table" role="region" aria-label="Readings" tabIndex={0}>
      <table className="table table-sm numeric">
        <thead>
          <tr>
            <th scope="col">Time</th>
            <th scope="col">Temperature</th>
            <th scope="col">Setpoint range</th>
            <th scope="col">Airflow</th>
          </tr>
        </thead>
        <tbody>
          {points.toReversed().map((point) => (
            <tr key={point.at}>
              <th scope="row">{formatDateTime(point.at)}</th>
              <td>{formatTemperature(point.zoneTemp)}</td>
              <td>{formatRange(point.heatSetpoint, point.coolSetpoint)}</td>
              <td>{formatAirflow(point.airflow)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
