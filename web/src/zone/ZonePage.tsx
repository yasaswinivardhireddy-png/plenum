import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { AlarmList } from '../alarms/AlarmList';
import { useGetZoneQuery } from '../api/api';
import { useAppSelector } from '../app/hooks';
import { selectCanOperate } from '../session/sessionSlice';
import { ErrorNotice } from '../shared/ErrorNotice';
import { formatDateTime, formatFloor } from '../shared/format';
import { Loading } from '../shared/Loading';
import { StateLabel } from '../shared/StateLabel';
import { usePageTitle } from '../shared/usePageTitle';
import { zoneState } from '../shared/zoneState';
import { CurrentValues } from './CurrentValues';
import { SetpointDialog } from './SetpointDialog';
import { TelemetryPanel } from './TelemetryPanel';
import './ZonePage.scss';

export function ZonePage() {
  const zoneId = Number(useParams().id);
  const { currentData: zone, error, refetch } = useGetZoneQuery(zoneId);
  const canOperate = useAppSelector(selectCanOperate);
  const [isDialogOpen, setIsDialogOpen] = useState(false);
  usePageTitle(zone?.name ?? 'Zone');

  if (!zone) {
    const isMissing = error && 'status' in error && error.status === 404;
    return error ? (
      <>
        <h1>Zone</h1>
        <ErrorNotice error={error} onRetry={isMissing ? undefined : refetch} />
        <Link to="/">Go to the overview</Link>
      </>
    ) : (
      <Loading text="Loading the zone…" />
    );
  }

  return (
    <>
      <div className="page-header">
        <div>
          <p className="zone-page__place">
            <Link to="/">Overview</Link>
            <span>{zone.siteName}</span>
            <span>{formatFloor(zone.floor)}</span>
          </p>
          <h1>
            {zone.name} <StateLabel state={zoneState(zone)} />
          </h1>
        </div>
        {canOperate && (
          <button type="button" className="btn btn-primary" onClick={() => setIsDialogOpen(true)}>
            Change setpoint
          </button>
        )}
      </div>

      {error && <ErrorNotice error={error} onRetry={refetch} />}
      {!zone.online && (
        <p className="alert alert-warning" role="status">
          The controller of this zone is offline
          {zone.lastSeen && `. It was last seen on ${formatDateTime(zone.lastSeen)}`}. Check its power and network.
        </p>
      )}

      <CurrentValues zone={zone} />
      <TelemetryPanel zoneId={zone.id} />

      <section className="zone-page__alarms" aria-labelledby="zone-alarms">
        <h2 id="zone-alarms">Alarms</h2>
        <AlarmList filter={{ state: 'all', zoneId: zone.id }} emptyText="This zone has never had an alarm." />
      </section>

      {isDialogOpen && <SetpointDialog zone={zone} onClose={() => setIsDialogOpen(false)} />}
    </>
  );
}
