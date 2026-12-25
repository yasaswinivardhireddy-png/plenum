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

export interface Gateway {
  id: string;
  siteId: number;
  siteName: string;
  online: boolean;
  lastSeen: string | null;
  controllers: number;
}

export interface Controller {
  gatewayId: string;
  siteId: number;
  siteName: string;
  /** The BACnet device number. It is unique for one gateway only. */
  instance: number;
  name: string;
  vendor: string;
  model: string;
  firmware: string;
  address: string;
  seenAt: string;
  zoneId: number | null;
  zoneName: string | null;
  floor: string | null;
}

/** The API returns more fields for a zone. The console needs only these. */
export interface Zone {
  id: number;
  name: string;
  floor: string;
}

export interface NewZone {
  gatewayId: string;
  controller: number;
  name: string;
  floor: string;
}
