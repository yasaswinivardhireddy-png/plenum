import { memo } from 'react';
import { Link } from 'react-router';
import type { Zone } from '../api/types';
import { ComfortBar } from '../shared/ComfortBar';
import { formatAirflow, formatDateTime, formatFloor, formatRange, formatTemperature } from '../shared/format';
import { StateLabel } from '../shared/StateLabel';
import { zoneState } from '../shared/zoneState';
import type { SiteGroup } from './overviewSelectors';
import './ZoneTable.scss';

export function ZoneTable({ site }: { site: SiteGroup }) {
  return (
    <div className="panel zone-table">
      <table className="table table-sm table-hover">
        <caption className="visually-hidden">Zones of {site.name}</caption>
        <thead>
          <tr>
            <th scope="col">Zone</th>
            <th scope="col">State</th>
            <th scope="col">Temperature</th>
            <th scope="col">Setpoint range</th>
            <th scope="col">Airflow</th>
            <th scope="col">Open alarms</th>
            <th scope="col">Last reading</th>
          </tr>
        </thead>
        {site.floors.map(({ floor, zones }) => (
          <tbody key={floor}>
            <tr>
              <th className="zone-table__floor" colSpan={7} scope="rowgroup">
                {formatFloor(floor)}
              </th>
            </tr>
            {zones.map((zone) => (
              <ZoneRow key={zone.id} zone={zone} />
            ))}
          </tbody>
        ))}
      </table>
    </div>
  );
}

const ZoneRow = memo(function ZoneRow({ zone }: { zone: Zone }) {
  const state = zoneState(zone);
  const { latest } = zone;

  return (
    <tr className={`zone-row zone-row--${state}`}>
      <th scope="row">
        <Link to={`/zones/${zone.id}`}>{zone.name}</Link>
      </th>
      <td>
        <StateLabel state={state} />
      </td>
      <td className="numeric zone-row__temperature">{latest ? formatTemperature(latest.zoneTemp) : '–'}</td>
      <td className="numeric">
        {latest ? (
          <div className="zone-row__range">
            {formatRange(latest.heatSetpoint, latest.coolSetpoint)}
            <ComfortBar point={latest} state={state} />
          </div>
        ) : (
          '–'
        )}
      </td>
      <td className="numeric">{latest && state !== 'off' ? formatAirflow(latest.airflow) : '–'}</td>
      <td className={`numeric ${zone.openAlarms > 0 ? 'zone-row__alarms' : ''}`}>{zone.openAlarms}</td>
      <td className="numeric">{latest ? formatDateTime(latest.at) : 'No readings yet'}</td>
    </tr>
  );
});
