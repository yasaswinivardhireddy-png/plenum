import { useState } from 'react';
import { useGetTelemetryQuery } from '../api/api';
import { Choice } from '../shared/Choice';
import { ErrorNotice } from '../shared/ErrorNotice';
import { Loading } from '../shared/Loading';
import { TelemetryChart } from './TelemetryChart';
import { TelemetryTable } from './TelemetryTable';
import './TelemetryPanel.scss';

const ranges = [
  { value: 1, text: '1 h' },
  { value: 6, text: '6 h' },
  { value: 24, text: '24 h' },
] as const;

export function TelemetryPanel({ zoneId }: { zoneId: number }) {
  const [hours, setHours] = useState<1 | 6 | 24>(6);
  const [isTable, setIsTable] = useState(false);
  const { currentData, error, refetch, fulfilledTimeStamp } = useGetTelemetryQuery(
    { zoneId, hours },
    // The API averages into 240 points, so a new one is ready after 1/240 of the range: 15 s for one hour.
    { pollingInterval: hours * 15_000, refetchOnMountOrArgChange: true },
  );

  return (
    <section className="panel telemetry" aria-labelledby="telemetry">
      <header className="panel-header">
        <h2 id="telemetry">History</h2>
        <div className="telemetry__tools">
          <Choice label="Time range" options={ranges} value={hours} onChange={setHours} />
          <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => setIsTable(!isTable)}>
            {isTable ? 'Show as chart' : 'Show as table'}
          </button>
        </div>
      </header>

      {error && <ErrorNotice error={error} onRetry={refetch} />}
      {!currentData && !error && <Loading text="Loading readings…" />}
      {currentData?.length === 0 && <p>There are no readings from the last {hours} h. Try a longer time range.</p>}
      {currentData && currentData.length > 0 && isTable && <TelemetryTable points={currentData} />}
      {currentData && currentData.length > 0 && !isTable && (
        <TelemetryChart points={currentData} hours={hours} end={fulfilledTimeStamp ?? 0} />
      )}
    </section>
  );
}
