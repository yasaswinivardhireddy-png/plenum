import type { Zone } from '../api/types';
import { ComfortBar } from '../shared/ComfortBar';
import { formatAirflow, formatDateTime, formatPercent, formatRange, formatTemperature } from '../shared/format';
import { zoneState } from '../shared/zoneState';
import './CurrentValues.scss';

export function CurrentValues({ zone }: { zone: Zone }) {
  const { latest } = zone;
  if (!latest) return <p className="panel">This zone has not sent any readings yet.</p>;

  const values = [
    { name: 'Airflow', value: formatAirflow(latest.airflow) },
    { name: 'Damper open', value: formatPercent(latest.damper) },
    { name: 'Reheat', value: formatPercent(latest.reheat) },
    { name: 'Discharge air', value: formatTemperature(latest.dischargeTemp) },
    { name: 'Supply air', value: formatTemperature(latest.supplyTemp) },
    { name: 'Room', value: latest.occupied ? 'Occupied' : 'Empty' },
  ];

  return (
    <section className="panel current-values" aria-labelledby="current-values">
      <header className="panel-header">
        <h2 id="current-values">Current values</h2>
        <p>
          Reading from {formatDateTime(latest.at)} · Controller {zone.controller} · Gateway {zone.gatewayId}
        </p>
      </header>
      <dl className="current-values__list numeric">
        <div className="current-values__temperature">
          <dt>Temperature</dt>
          <dd>{formatTemperature(latest.zoneTemp)}</dd>
        </div>
        <div className="current-values__setpoint">
          <dt>Setpoint range</dt>
          <dd>
            {formatRange(latest.heatSetpoint, latest.coolSetpoint)}
            <ComfortBar point={latest} state={zoneState(zone)} />
          </dd>
        </div>
        {values.map(({ name, value }) => (
          <div key={name}>
            <dt>{name}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}
