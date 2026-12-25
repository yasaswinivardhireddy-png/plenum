import type { Alarm, Diagnosis, Point, Proposal, Role, Session, Site, Zone } from '../api/types';

export const sites: Site[] = [
  { id: 1, name: 'Tower', city: 'Leeds', zones: 2, openAlarms: 1 },
  { id: 2, name: 'Harbour', city: 'Bristol', zones: 1, openAlarms: 0 },
];

export function makePoint(values: Partial<Point> = {}): Point {
  return {
    at: '2026-03-02T10:00:00Z',
    zoneTemp: 22,
    coolSetpoint: 24,
    heatSetpoint: 21,
    airflow: 120,
    damper: 40,
    reheat: 0,
    dischargeTemp: 14,
    supplyTemp: 13,
    occupied: true,
    ...values,
  };
}

export function makeZone(values: Partial<Zone> = {}): Zone {
  return {
    id: 1,
    siteId: 1,
    siteName: 'Tower',
    name: 'Room 1',
    floor: '1',
    controller: 1201,
    gatewayId: 'gw-1',
    online: true,
    lastSeen: '2026-03-02T10:00:00Z',
    openAlarms: 0,
    latest: makePoint(),
    ...values,
  };
}

export const diagnosis: Diagnosis = {
  cause: 'The damper is stuck',
  confidence: 0.86,
  summary: 'The airflow does not follow the damper command.',
  evidence: ['Damper command at 95%', 'Airflow is 60 L/s'],
  by: 'Plenum assistant',
  at: '2026-03-02T09:02:00Z',
};

export const proposal: Proposal = {
  id: 70,
  action: 'setpoint',
  coolSetpoint: 24,
  heatSetpoint: 22,
  reason: 'The room cools down too fast.',
  status: 'pending',
  decidedBy: null,
};

export function makeAlarm(values: Partial<Alarm> = {}): Alarm {
  return {
    id: 7,
    zoneId: 1,
    zoneName: 'Room 1',
    siteId: 1,
    siteName: 'Tower',
    kind: 'too-warm',
    severity: 'high',
    detail: 'More than 1 °C above the cooling setpoint.',
    raisedAt: '2026-03-02T09:00:00Z',
    clearedAt: null,
    acknowledgedBy: null,
    acknowledgedAt: null,
    workOrder: null,
    diagnosis: null,
    proposal: null,
    ...values,
  };
}

export function makeSession(role: Role = 'Operator', values: Partial<Session> = {}): Session {
  return {
    token: 'token-1',
    expiresAt: new Date(Date.now() + 8 * 3_600_000).toISOString(),
    user: { email: 'olga@meridian.example', name: 'Olga Berg', role, tenantId: 't1', tenantName: 'Meridian' },
    ...values,
  };
}
