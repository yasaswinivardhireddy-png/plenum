import type { ZoneState } from './zoneState';

/** The same three air streams as in favicon.svg. */
export function Logo() {
  return (
    <svg className="logo" viewBox="0 0 32 32" width="28" height="28" aria-hidden="true">
      <g fill="none" strokeLinecap="round" strokeWidth="3">
        <path stroke="#6fb3ff" d="M4 10h14a3.5 3.5 0 1 0-3.4-4.4" />
        <path stroke="#fff" d="M4 16h22" />
        <path stroke="#f2a48d" d="M4 22h14a3.5 3.5 0 1 1-3.4 4.4" />
      </g>
    </svg>
  );
}

const stateShapes: Record<ZoneState, string> = {
  ok: 'M2.5 6.5 5 9l4.5-5.5', // check mark
  warm: 'M6 10V2.5M2.5 6 6 2.5 9.5 6', // arrow up
  cold: 'M6 2v7.5M2.5 6 6 9.5 9.5 6', // arrow down
  off: 'M3 3l6 6M9 3 3 9', // cross
};

/** A different shape for every state, so that colour is not the only signal. */
export function StateIcon({ state }: { state: ZoneState }) {
  return (
    <svg className="state-icon" viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
      <path d={stateShapes[state]} fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
    </svg>
  );
}

export function SparkIcon() {
  return (
    <svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true">
      <path fill="currentColor" d="M7 1l1.6 4.4L13 7 8.6 8.6 7 13 5.4 8.6 1 7l4.4-1.6z" />
      <path fill="currentColor" d="M13 10l.7 1.8 1.8.7-1.8.7L13 15l-.7-1.8-1.8-.7 1.8-.7z" />
    </svg>
  );
}
