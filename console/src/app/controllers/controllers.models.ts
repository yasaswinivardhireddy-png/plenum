import { Controller } from '../api/models';

/** The part of a controller that the user can change. All three values are null while it is unassigned. */
export type Assignment = Pick<Controller, 'zoneId' | 'zoneName' | 'floor'>;

/** A controller as the console shows it: the data from the API and what the user is doing with it. */
export interface ControllerRow extends Controller {
  /** The API has no single id for a controller, so this one combines the gateway and the device number. */
  id: string;
  /** Marked for the bulk assignment. */
  selected: boolean;
  /** Set only while a change is being saved: the values to go back to if the save fails. */
  rollback: Assignment | null;
  /** The last change that could not be saved. */
  failed: FailedChange | null;
}

export interface FailedChange {
  message: string;
  /** What the user has entered, so that nobody has to type it again. Null after a failed unassignment. */
  zoneName: string | null;
  floor: string | null;
}

export interface ControllerFilter {
  search: string;
  status: 'all' | 'unassigned' | 'assigned';
  siteId: number | null;
}

/** One zone that the user wants to create. */
export interface ZoneDraft {
  controller: ControllerRow;
  zoneName: string;
  floor: string;
}

export interface BulkItem extends ZoneDraft {
  status: 'waiting' | 'saved' | 'failed';
  message: string | null;
}

export type OpenDialog =
  { kind: 'zone' | 'unassign'; controller: ControllerRow } | { kind: 'bulk'; controllers: ControllerRow[] };

export function controllerId({ gatewayId, instance }: Controller): string {
  return `${gatewayId}/${instance}`;
}

export function isAssigned(controller: Controller): boolean {
  return controller.zoneName !== null;
}

/** The bulk assignment takes only unassigned controllers that have no unsaved change. */
export function isSelectable(row: ControllerRow): boolean {
  return !isAssigned(row) && row.rollback === null;
}
