// The JSON of the REST API and the live hub. Temperatures are in °C, airflow is in L/s, damper and reheat are in
// percent, and every time is an ISO 8601 string in UTC.

export type Role = 'Viewer' | 'Operator' | 'Admin' | 'Agent';

export interface User {
  email: string;
  name: string;
  role: Role;
  tenantId: string;
  tenantName: string;
}

export interface Session {
  token: string;
  expiresAt: string;
  user: User;
}

export interface Site {
  id: number;
  name: string;
  city: string;
  zones: number;
  openAlarms: number;
}

export interface Point {
  at: string;
  zoneTemp: number;
  coolSetpoint: number;
  heatSetpoint: number;
  airflow: number;
  damper: number;
  reheat: number;
  dischargeTemp: number;
  supplyTemp: number;
  occupied: boolean;
}

export interface Zone {
  id: number;
  siteId: number;
  siteName: string;
  name: string;
  floor: string;
  controller: number;
  gatewayId: string;
  online: boolean;
  lastSeen: string | null;
  openAlarms: number;
  latest: Point | null;
}

export interface SetpointResult {
  status: 'confirmed';
  coolSetpoint: number;
  heatSetpoint: number;
  roundTripMs: number;
}

export interface Diagnosis {
  cause: string;
  confidence: number;
  summary: string;
  evidence: string[];
  by: string;
  at: string;
}

export interface Proposal {
  id: number;
  action: 'setpoint' | 'work-order';
  coolSetpoint: number | null;
  heatSetpoint: number | null;
  reason: string;
  status: 'pending' | 'approved' | 'rejected';
  decidedBy: string | null;
}

export interface Alarm {
  id: number;
  zoneId: number;
  zoneName: string;
  siteId: number;
  siteName: string;
  kind: 'too-warm' | 'too-cold' | 'offline';
  severity: 'high' | 'medium' | 'low';
  detail: string;
  raisedAt: string;
  clearedAt: string | null;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  workOrder: number | null;
  diagnosis: Diagnosis | null;
  proposal: Proposal | null;
}

export interface AlarmPage {
  items: Alarm[];
  next: string | null;
}
