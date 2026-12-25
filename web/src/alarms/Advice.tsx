import type { Diagnosis, Proposal as ProposalData } from '../api/types';
import { formatDateTime, formatPercent } from '../shared/format';
import { SparkIcon } from '../shared/icons';
import { Proposal } from './Proposal';
import './Advice.scss';

/** Everything the AI wrote about an alarm, in one block with one label. */
export function Advice({ diagnosis, proposal }: { diagnosis: Diagnosis | null; proposal: ProposalData | null }) {
  return (
    <section className="advice">
      <p className="advice__label">
        <SparkIcon />
        AI-generated {diagnosis ? 'diagnosis' : 'proposal'}
        {diagnosis && <span className="advice__confidence">{formatConfidence(diagnosis.confidence)}</span>}
      </p>

      {diagnosis && (
        <div className="advice__diagnosis">
          <div>
            <h4>{diagnosis.cause}</h4>
            <p>{diagnosis.summary}</p>
          </div>
          <div>
            <h4>Evidence</h4>
            <ul>
              {diagnosis.evidence.map((item) => (
                <li key={item}>{item}</li>
              ))}
            </ul>
          </div>
          <p className="advice__source">
            Written by {diagnosis.by} on {formatDateTime(diagnosis.at)}. It can be wrong: check the evidence before you act.
          </p>
        </div>
      )}

      {proposal && <Proposal proposal={proposal} />}
    </section>
  );
}

// The API contract does not say whether the confidence is a share (0.86) or a percentage (86).
const formatConfidence = (value: number) => `${formatPercent(value <= 1 ? value * 100 : value)} confidence`;
