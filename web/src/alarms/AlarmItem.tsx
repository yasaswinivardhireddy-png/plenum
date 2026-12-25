import { Link } from 'react-router';
import { useAcknowledgeAlarmMutation, useCreateWorkOrderMutation } from '../api/api';
import type { Alarm } from '../api/types';
import { useAppSelector } from '../app/hooks';
import { selectCanOperate } from '../session/sessionSlice';
import { ActionButton } from '../shared/ActionButton';
import { ErrorNotice } from '../shared/ErrorNotice';
import { formatDateTime } from '../shared/format';
import { Advice } from './Advice';
import './AlarmItem.scss';

const kinds: Record<Alarm['kind'], string> = { 'too-warm': 'Too warm', 'too-cold': 'Too cold', offline: 'Offline' };
const severities: Record<Alarm['severity'], string> = { high: 'High', medium: 'Medium', low: 'Low' };

interface Props {
  alarm: Alarm;
  /** True on the zone page, where repeating the name of the zone would be noise. */
  isZoneKnown: boolean;
}

export function AlarmItem({ alarm, isZoneKnown }: Props) {
  const canOperate = useAppSelector(selectCanOperate);
  const [acknowledge, { error: acknowledgeError }] = useAcknowledgeAlarmMutation();
  const [createWorkOrder, workOrderRequest] = useCreateWorkOrderMutation();
  const error = acknowledgeError ?? workOrderRequest.error;
  const isOpen = alarm.clearedAt === null;
  const titleId = `alarm-${alarm.id}`;

  return (
    <article
      className={`panel alarm alarm--${isOpen ? alarm.severity : 'cleared'}`}
      aria-labelledby={titleId}
      tabIndex={-1}
    >
      <div className="alarm__facts">
        <h3 id={titleId}>
          {kinds[alarm.kind]}
          {!isZoneKnown && (
            <>
              {' in '}
              <Link to={`/zones/${alarm.zoneId}`}>{alarm.zoneName}</Link>
            </>
          )}
        </h3>
        <p className="alarm__meta">
          <span className="alarm__severity">{severities[alarm.severity]} priority</span>
          <span>{isOpen ? 'Open' : 'Cleared'}</span>
          {!isZoneKnown && <span>{alarm.siteName}</span>}
        </p>
        <p>{alarm.detail}</p>

        <dl className="alarm__times">
          <dt>Raised</dt>
          <dd>{formatDateTime(alarm.raisedAt)}</dd>
          {alarm.clearedAt && (
            <>
              <dt>Cleared</dt>
              <dd>{formatDateTime(alarm.clearedAt)}</dd>
            </>
          )}
          {alarm.acknowledgedAt && (
            <>
              <dt>Acknowledged</dt>
              <dd>
                {formatDateTime(alarm.acknowledgedAt)} by {alarm.acknowledgedBy}
              </dd>
            </>
          )}
          {alarm.workOrder !== null && (
            <>
              <dt>Work order</dt>
              <dd>
                <a href={`/workorders/WorkOrder.aspx?number=${alarm.workOrder}`}>Number {alarm.workOrder}</a>
              </dd>
            </>
          )}
        </dl>

        {error && <ErrorNotice error={error} />}
        {canOperate && (
          <div className="alarm__actions">
            {isOpen && !alarm.acknowledgedAt && (
              <ActionButton className="btn btn-sm btn-outline-primary" onClick={() => void acknowledge(alarm.id)}>
                Acknowledge
              </ActionButton>
            )}
            {alarm.workOrder === null && (
              <ActionButton
                className="btn btn-sm btn-outline-primary"
                busyText={workOrderRequest.isLoading && 'Creating…'}
                onClick={() => void createWorkOrder(alarm.id)}
              >
                Create work order
              </ActionButton>
            )}
          </div>
        )}
      </div>

      {(alarm.diagnosis || alarm.proposal) && <Advice diagnosis={alarm.diagnosis} proposal={alarm.proposal} />}
    </article>
  );
}
