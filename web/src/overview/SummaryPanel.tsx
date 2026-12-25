import { StateIcon } from '../shared/icons';
import type { ZoneState } from '../shared/zoneState';
import type { Summary } from './overviewSelectors';
import './SummaryPanel.scss';

const states: { state: ZoneState; text: string }[] = [
  { state: 'ok', text: 'Comfortable' },
  { state: 'warm', text: 'Too warm' },
  { state: 'cold', text: 'Too cold' },
  { state: 'off', text: 'Offline' },
];

export function SummaryPanel({ summary }: { summary: Summary }) {
  return (
    <section className="panel summary" aria-label="Summary">
      <dl className="summary__values">
        <div>
          <dt>Zones</dt>
          <dd>{summary.zones}</dd>
        </div>
        {states.map(({ state, text }) => (
          <div key={state} className={summary[state] > 0 ? `summary__state--${state}` : undefined}>
            <dt>
              <StateIcon state={state} />
              {text}
            </dt>
            <dd>{summary[state]}</dd>
          </div>
        ))}
        <div className={summary.openAlarms > 0 ? 'summary__alarms' : undefined}>
          <dt>Open alarms</dt>
          <dd>{summary.openAlarms}</dd>
        </div>
      </dl>
      <ShareLine summary={summary} />
    </section>
  );
}

/** The parts of the line in percent, one after the other. */
function lineParts(summary: Summary) {
  let start = 0;
  return states.map(({ state }) => {
    const width = (100 * summary[state]) / Math.max(summary.zones, 1);
    const part = { state, start, width };
    start += width;
    return part;
  });
}

/** The share of every state as one coloured line. It repeats the numbers, so screen readers skip it. */
function ShareLine({ summary }: { summary: Summary }) {
  return (
    <svg className="summary__shares" width="100%" height="6" aria-hidden="true">
      {lineParts(summary).map(({ state, start, width }) => (
        <rect key={state} className={`summary__share--${state}`} x={`${start}%`} width={`${width}%`} height="6" />
      ))}
    </svg>
  );
}
