import { Controller, User } from '../api/models';
import { ControllerRow, controllerId } from '../controllers/controllers.models';

export function controller(changes: Partial<Controller> = {}): Controller {
  return {
    gatewayId: 'gw-1',
    siteId: 1,
    siteName: 'Harbour House',
    instance: 101,
    name: 'VAV-1',
    vendor: 'Trane',
    model: 'UC210',
    firmware: '4.2.1',
    address: '10.20.1.101',
    seenAt: '2026-01-15T08:30:00Z',
    zoneId: null,
    zoneName: null,
    floor: null,
    ...changes,
  };
}

export function row(data: Controller, changes: Partial<ControllerRow> = {}): ControllerRow {
  return { ...data, id: controllerId(data), selected: false, rollback: null, failed: null, ...changes };
}

/** Three unassigned controllers: VAV-1, VAV-2 and VAV-3. */
export const threeControllers = [1, 2, 3].map((n) => controller({ instance: 100 + n, name: `VAV-${n}` }));

export function user(changes: Partial<User> = {}): User {
  return {
    email: 'admin@meridian.example',
    name: 'Ada Berg',
    role: 'Admin',
    tenantId: 'meridian',
    tenantName: 'Meridian Property Group',
    ...changes,
  };
}
