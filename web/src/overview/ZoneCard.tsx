import { memo } from 'react';
import { Link } from 'react-router';
import type { Zone } from '../api/types';
import { ComfortBar } from '../shared/ComfortBar';
import { formatAirflow, formatDateTime, formatRange, formatTemperature } from '../shared/format';
import { StateLabel } from '../shared/StateLabel';
import { zoneState } from '../shared/zoneState';
import './ZoneCard.scss';

/** Memoised: a live message changes a few zones, and only their cards are drawn again. */
export const ZoneCard = memo(function ZoneCard({ zone }: { zone: Zone }) {
  const state = zoneState(zone);
  const { latest, openAlarms } = zone;
  const alarms = openAlarms > 0 && (
    <p className="zone-card__alarms">{openAlarms === 1 ? '1 alarm' : `${openAlarms} alarms`}</p>
  );

  return (
    <li className={`zone-card zone-card--${state}`}>
      <div className="zone-card__title">
        <Link className="stretched-link" to={`/zones/${zone.id}`}>
          {zone.name}
        </Link>
        <StateLabel state={state} />
      </div>

      {latest ? (
        <>
          <div className="zone-card__reading">
            <p className="zone-card__temperature numeric">{formatTemperature(latest.zoneTemp)}</p>
            {alarms}
          </div>
          <ComfortBar point={latest} state={state} />
          <dl className="zone-card__values numeric">
            <dt>Setpoint</dt>
            <dd>{formatRange(latest.heatSetpoint, latest.coolSetpoint)}</dd>
            {state === 'off' ? (
              <>
                <dt>Last seen</dt>
                <dd>{formatDateTime(zone.lastSeen ?? latest.at)}</dd>
              </>
            ) : (
              <>
                <dt>Airflow</dt>
                <dd>{formatAirflow(latest.airflow)}</dd>
              </>
            )}
          </dl>
        </>
      ) : (
        <div className="zone-card__reading">
          <p className="zone-card__empty">No readings yet</p>
          {alarms}
        </div>
      )}
    </li>
  );
});
