import { stateLabels, type ZoneState } from './zoneState';
import { StateIcon } from './icons';
import './StateLabel.scss';

export function StateLabel({ state }: { state: ZoneState }) {
  return (
    <span className={`state state--${state} state-label`}>
      <StateIcon state={state} />
      {stateLabels[state]}
    </span>
  );
}
