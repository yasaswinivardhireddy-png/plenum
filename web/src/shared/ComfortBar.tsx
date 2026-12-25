import type { Point } from '../api/types';
import type { ZoneState } from './zoneState';
import { HIGHEST, LOWEST } from '../zone/setpointRules';
import './ComfortBar.scss';

/** The position on a scale from 16 to 30 °C. Temperatures outside of it are shown at the end of the scale. */
function position(temperature: number) {
  const share = (temperature - LOWEST) / (HIGHEST - LOWEST);
  return 100 * Math.min(Math.max(share, 0), 1);
}

interface Props {
  point: Pick<Point, 'zoneTemp' | 'heatSetpoint' | 'coolSetpoint'>;
  state: ZoneState;
}

/** Shows where the temperature is compared with the setpoint range. The same values are always next to it as text. */
export function ComfortBar({ point, state }: Props) {
  const low = position(point.heatSetpoint);
  const high = position(point.coolSetpoint);
  return (
    <svg className={`comfort-bar comfort-bar--${state}`} width="100%" height="12" aria-hidden="true">
      <line className="comfort-bar__scale" x1="0" x2="100%" y1="6" y2="6" />
      <rect className="comfort-bar__range" x={`${low}%`} width={`${high - low}%`} y="3" height="6" rx="3" />
      <circle className="comfort-bar__marker" cx={`${position(point.zoneTemp)}%`} cy="6" r="4.5" />
    </svg>
  );
}
