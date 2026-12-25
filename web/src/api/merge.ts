import type { Alarm, AlarmPage, Zone } from './types';

export interface AlarmFilter {
  state: 'open' | 'cleared' | 'all';
  siteId?: number;
  zoneId?: number;
}

// The functions below change their first argument. They are used as Immer recipes on the RTK Query cache.

/** Replaces the zones that changed and adds the ones that are new. All other zones stay the same objects. */
export function mergeZones(zones: Zone[], changed: Zone[]) {
  const positions = new Map(zones.map((zone, index) => [zone.id, index]));
  for (const zone of changed) {
    const position = positions.get(zone.id);
    if (position === undefined) zones.push(zone);
    else zones[position] = zone;
  }
}

function belongsInList(alarm: Alarm, { state, siteId, zoneId }: AlarmFilter) {
  return (
    (state === 'all' || (state === 'open') === (alarm.clearedAt === null)) &&
    (siteId === undefined || siteId === alarm.siteId) &&
    (zoneId === undefined || zoneId === alarm.zoneId)
  );
}

/** Puts a new or changed alarm in its place in a list that is sorted newest first and loaded page by page. */
export function mergeAlarm(pages: AlarmPage[], alarm: Alarm, filter: AlarmFilter) {
  const belongs = belongsInList(alarm, filter);

  for (const { items } of pages) {
    const index = items.findIndex((item) => item.id === alarm.id);
    if (index >= 0) {
      if (belongs) items[index] = alarm;
      else items.splice(index, 1);
      return;
    }
  }
  if (!belongs) return;

  for (const { items } of pages) {
    const index = items.findIndex((item) => Date.parse(item.raisedAt) < Date.parse(alarm.raisedAt));
    if (index >= 0) {
      items.splice(index, 0, alarm);
      return;
    }
  }

  // It is older than everything that is loaded. If there are more pages, it arrives with one of them.
  const lastPage = pages.at(-1);
  if (lastPage?.next === null) lastPage.items.push(alarm);
}
