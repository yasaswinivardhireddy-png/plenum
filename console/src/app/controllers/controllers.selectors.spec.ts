import { Controller } from '../api/models';
import { controller } from '../testing/test-data';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';
import { ControllerFilter, controllerId } from './controllers.models';
import { controllersFeature } from './controllers.reducer';
import { selectBulkProgress, selectCounts, selectSites, selectVisible } from './controllers.selectors';

const { reducer } = controllersFeature;

const lobby = controller({ instance: 10, name: 'VAV-10', zoneId: 1, zoneName: 'Lobby', floor: 'Ground' });
const second = controller({ instance: 2, name: 'VAV-2', address: '10.20.1.2' });
const mill = controller({ gatewayId: 'gw-2', siteId: 2, siteName: 'Mill Lane', instance: 4711, name: 'AHU-1' });

function stateWith(controllers: Controller[], filter: Partial<ControllerFilter> = {}) {
  const loaded = reducer(undefined, ControllersApiActions.loadSucceeded({ controllers }));
  return { controllers: reducer(loaded, ControllersPageActions.filterChanged({ filter })) };
}

const visibleNames = (filter: Partial<ControllerFilter>) =>
  selectVisible(stateWith([lobby, second, mill], filter)).map(({ name }) => name);

describe('controllers selectors', () => {
  it('sorts by site and then by name, with numbers in their natural order', () => {
    expect(visibleNames({})).toEqual(['VAV-2', 'VAV-10', 'AHU-1']);
  });

  it('filters by status', () => {
    expect(visibleNames({ status: 'assigned' })).toEqual(['VAV-10']);
    expect(visibleNames({ status: 'unassigned' })).toEqual(['VAV-2', 'AHU-1']);
  });

  it('filters by site', () => {
    expect(visibleNames({ siteId: 2 })).toEqual(['AHU-1']);
  });

  it.each([
    { field: 'name', search: 'ahu', found: 'AHU-1' },
    { field: 'device number', search: '4711', found: 'AHU-1' },
    { field: 'address', search: '10.20.1.2', found: 'VAV-2' },
    { field: 'zone', search: ' lobby ', found: 'VAV-10' },
  ])('searches in the $field and ignores case and outer spaces', ({ search, found }) => {
    expect(visibleNames({ search })).toEqual([found]);
  });

  it('counts what matches the search and the site, for every status', () => {
    const controllers = [lobby, second, mill];

    expect(selectCounts(stateWith(controllers))).toEqual({ all: 3, unassigned: 2, assigned: 1 });
    expect(selectCounts(stateWith(controllers, { siteId: 1, status: 'assigned' }))).toEqual({
      all: 2,
      unassigned: 1,
      assigned: 1,
    });
  });

  it('keeps a row with an error message in the list although its status does not match the filter', () => {
    const { controllers } = stateWith([lobby], { status: 'assigned' });
    const row = controllers.entities[controllerId(lobby)]!;
    const unassigned = reducer(controllers, ControllersPageActions.unassignConfirmed({ controller: row, zoneId: 1 }));
    expect(selectVisible({ controllers: unassigned })).toEqual([]);

    const failed = reducer(
      reducer(unassigned, ControllersPageActions.filterChanged({ filter: { status: 'unassigned' } })),
      ControllersApiActions.saveFailed({ controllerId: row.id, message: 'No connection' }),
    );
    expect(selectVisible({ controllers: failed })).toHaveLength(1);
  });

  it('lists every site once', () => {
    expect(selectSites(stateWith([lobby, second, mill]))).toEqual([
      { id: 1, name: 'Harbour House' },
      { id: 2, name: 'Mill Lane' },
    ]);
  });

  it('does not calculate the list again when something else in the store changes', () => {
    const state = stateWith([lobby, second, mill], { search: 'vav' });
    const before = selectVisible(state);
    const withDialog = reducer(state.controllers, ControllersPageActions.dialogClosed());

    expect(selectVisible({ controllers: withDialog })).toBe(before);
  });

  it('has no bulk progress until a bulk assignment starts', () => {
    expect(selectBulkProgress(stateWith([second]))).toBeNull();
  });
});
