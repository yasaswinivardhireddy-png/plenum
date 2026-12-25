import { describe, expect, it } from 'vitest';
import { api } from '../api/api';
import { createStore } from '../app/store';
import { layoutChosen, siteChosen } from '../app/uiSlice';
import { makePoint, makeZone } from '../test/fixtures';
import { groupZones, selectSiteGroups, selectSummary, summarise } from './overviewSelectors';

const warm = makePoint({ zoneTemp: 27 });
const cold = makePoint({ zoneTemp: 18 });

const zones = [
  makeZone({ id: 1, name: 'Room 10', floor: '2' }),
  makeZone({ id: 2, name: 'Room 9', floor: '2', latest: warm, openAlarms: 2 }),
  makeZone({ id: 3, name: 'Lobby', floor: '10', latest: cold, openAlarms: 1 }),
  makeZone({ id: 4, name: 'Lab', siteId: 2, siteName: 'Harbour', online: false, latest: warm }),
];

async function storeWithZones() {
  const store = createStore();
  await store.dispatch(api.util.upsertQueryData('getZones', undefined, zones));
  return store;
}

describe('summarise', () => {
  it('counts zones by state and adds up the open alarms', () => {
    expect(summarise(zones)).toEqual({ zones: 4, ok: 1, warm: 1, cold: 1, off: 1, openAlarms: 3 });
  });

  it('is all zeros without zones', () => {
    expect(summarise([])).toEqual({ zones: 0, ok: 0, warm: 0, cold: 0, off: 0, openAlarms: 0 });
  });
});

describe('groupZones', () => {
  it('groups by site and floor, and sorts numbers as numbers', () => {
    const groups = groupZones(zones).map((site) => ({
      site: site.name,
      floors: site.floors.map(({ floor, zones: floorZones }) => [floor, ...floorZones.map((zone) => zone.name)]),
    }));

    expect(groups).toEqual([
      { site: 'Harbour', floors: [['1', 'Lab']] },
      {
        site: 'Tower',
        floors: [
          ['2', 'Room 9', 'Room 10'],
          ['10', 'Lobby'],
        ],
      },
    ]);
  });
});

describe('overview selectors', () => {
  it('follow the site filter', async () => {
    const store = await storeWithZones();
    expect(selectSummary(store.getState()).zones).toBe(4);

    store.dispatch(siteChosen(2));
    expect(selectSummary(store.getState())).toMatchObject({ zones: 1, off: 1, openAlarms: 0 });
    expect(selectSiteGroups(store.getState()).map((site) => site.name)).toEqual(['Harbour']);
  });

  it('do not calculate again when something else in the store changes', async () => {
    const store = await storeWithZones();
    const before = selectSiteGroups(store.getState());
    store.dispatch(layoutChosen('table'));
    expect(selectSiteGroups(store.getState())).toBe(before);
  });
});
