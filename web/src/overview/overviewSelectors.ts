import { createSelector } from '@reduxjs/toolkit';
import { api } from '../api/api';
import type { Zone } from '../api/types';
import type { RootState } from '../app/store';
import { selectSiteId } from '../app/uiSlice';
import { zoneState, type ZoneState } from '../shared/zoneState';

export interface Summary extends Record<ZoneState, number> {
  zones: number;
  openAlarms: number;
}

export interface FloorGroup {
  floor: string;
  zones: Zone[];
}

export interface SiteGroup {
  id: number;
  name: string;
  summary: Summary;
  floors: FloorGroup[];
}

const NO_ZONES: Zone[] = [];
const byName = new Intl.Collator('en', { numeric: true }).compare; // "Room 2" comes before "Room 10".

export function summarise(zones: Zone[]): Summary {
  const summary: Summary = { zones: zones.length, ok: 0, warm: 0, cold: 0, off: 0, openAlarms: 0 };
  for (const zone of zones) {
    summary[zoneState(zone)] += 1;
    summary.openAlarms += zone.openAlarms;
  }
  return summary;
}

export function groupZones(zones: Zone[]): SiteGroup[] {
  return [...Map.groupBy(zones, (zone) => zone.siteId)]
    .map(([id, siteZones]) => ({
      id,
      name: siteZones[0]?.siteName ?? '',
      summary: summarise(siteZones),
      floors: [...Map.groupBy(siteZones, (zone) => zone.floor)]
        .map(([floor, floorZones]) => ({ floor, zones: floorZones.sort((a, b) => byName(a.name, b.name)) }))
        .sort((a, b) => byName(a.floor, b.floor)),
    }))
    .sort((a, b) => byName(a.name, b.name));
}

const selectZonesResult = api.endpoints.getZones.select();
const selectZones = (state: RootState) => selectZonesResult(state).data ?? NO_ZONES;

const selectVisibleZones = createSelector([selectZones, selectSiteId], (zones, siteId) =>
  siteId === null ? zones : zones.filter((zone) => zone.siteId === siteId),
);

export const selectSummary = createSelector([selectVisibleZones], summarise);
export const selectSiteGroups = createSelector([selectVisibleZones], groupZones);
