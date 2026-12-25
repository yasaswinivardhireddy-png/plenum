import type { Zone } from '../api/types';

export type ZoneState = 'ok' | 'warm' | 'cold' | 'off';

export const stateLabels: Record<ZoneState, string> = { ok: 'OK', warm: 'Warm', cold: 'Cold', off: 'Offline' };

/** Temperatures up to this many degrees outside the setpoint range are normal while the controller is regulating. */
const TOLERANCE = 1;

export function zoneState({ online, latest }: Pick<Zone, 'online' | 'latest'>): ZoneState {
  if (!online || !latest) return 'off';
  if (latest.zoneTemp < latest.heatSetpoint - TOLERANCE) return 'cold';
  if (latest.zoneTemp > latest.coolSetpoint + TOLERANCE) return 'warm';
  return 'ok';
}
