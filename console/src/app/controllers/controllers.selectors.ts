import { createSelector } from '@ngrx/store';
import { ControllerRow, isAssigned } from './controllers.models';
import { adapter, controllersFeature } from './controllers.reducer';

const { selectAll } = adapter.getSelectors(controllersFeature.selectControllersState);

function matchesSearch(row: ControllerRow, search: string): boolean {
  const text = search.trim().toLowerCase();
  return [row.name, String(row.instance), row.address, row.vendor, row.model, row.zoneName, row.floor].some((value) =>
    value?.toLowerCase().includes(text),
  );
}

export const selectTotal = createSelector(selectAll, (rows) => rows.length);

export const selectSites = createSelector(selectAll, (rows) => {
  const names = new Map(rows.map((row) => [row.siteId, row.siteName]));
  return [...names].map(([id, name]) => ({ id, name }));
});

/** The search and the site filter. The numbers on the status buttons count these rows. */
const selectMatching = createSelector(selectAll, controllersFeature.selectFilter, (rows, { search, siteId }) =>
  rows.filter((row) => (siteId === null || row.siteId === siteId) && matchesSearch(row, search)),
);

export const selectCounts = createSelector(selectMatching, (rows) => {
  const assigned = rows.filter(isAssigned).length;
  return { all: rows.length, unassigned: rows.length - assigned, assigned };
});

/** A row with an error message stays in the list, whatever its status is, until the user has dismissed the message. */
export const selectVisible = createSelector(selectMatching, controllersFeature.selectFilter, (rows, { status }) =>
  rows.filter((row) => status === 'all' || row.failed !== null || isAssigned(row) === (status === 'assigned')),
);

export const selectSelected = createSelector(selectAll, (rows) => rows.filter((row) => row.selected));

export const selectWaitingBulkItems = createSelector(controllersFeature.selectBulk, (items) =>
  items.filter((item) => item.status === 'waiting'),
);

/** The progress of the bulk assignment, or null when there is none. */
export const selectBulkProgress = createSelector(controllersFeature.selectBulk, (items) => {
  if (items.length === 0) return null;
  const failed = items.filter((item) => item.status === 'failed');
  const saved = items.filter((item) => item.status === 'saved').length;
  return { total: items.length, saved, failed, running: saved + failed.length < items.length };
});
