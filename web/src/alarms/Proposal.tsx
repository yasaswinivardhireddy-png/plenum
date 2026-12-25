import { useDecideProposalMutation } from '../api/api';
import type { Proposal as ProposalData } from '../api/types';
import { useAppSelector } from '../app/hooks';
import { selectCanOperate } from '../session/sessionSlice';
import { ActionButton } from '../shared/ActionButton';
import { ErrorNotice } from '../shared/ErrorNotice';
import { formatRange } from '../shared/format';

function actionText({ action, heatSetpoint, coolSetpoint }: ProposalData) {
  if (action === 'work-order') return 'Create a work order';
  if (heatSetpoint === null || coolSetpoint === null) return 'Change the setpoint';
  return `Change the setpoint range to ${formatRange(heatSetpoint, coolSetpoint)}`;
}

/** A step that the AI proposes. Nothing happens until a person approves it. */
export function Proposal({ proposal }: { proposal: ProposalData }) {
  const canOperate = useAppSelector(selectCanOperate);
  const [decide, { isLoading, originalArgs, error }] = useDecideProposalMutation();
  const { id, status, decidedBy, reason } = proposal;
  const running = isLoading && originalArgs?.decision;

  return (
    <div className="proposal">
      <div className="proposal__text">
        <h4>Proposed: {actionText(proposal)}</h4>
        <p>{reason}</p>
      </div>
      {error && <ErrorNotice error={error} />}

      {status !== 'pending' && (
        <p className="proposal__decision">
          {status === 'approved' ? 'Approved' : 'Rejected'}
          {decidedBy && ` by ${decidedBy}`}
        </p>
      )}
      {status === 'pending' && !canOperate && <p className="proposal__decision">Waiting for an operator</p>}
      {status === 'pending' && canOperate && (
        <div className="proposal__buttons">
          <ActionButton
            className="btn btn-sm btn-primary"
            busyText={running === 'approve' && 'Approving…'}
            disabled={running === 'reject'}
            onClick={() => void decide({ id, decision: 'approve' })}
          >
            Approve
          </ActionButton>
          <ActionButton
            className="btn btn-sm btn-outline-secondary"
            busyText={running === 'reject' && 'Rejecting…'}
            disabled={running === 'approve'}
            onClick={() => void decide({ id, decision: 'reject' })}
          >
            Reject
          </ActionButton>
        </div>
      )}
    </div>
  );
}
