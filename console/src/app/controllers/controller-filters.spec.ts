import { render } from '../testing/render';
import { controller, threeControllers } from '../testing/test-data';
import { ControllerFilters } from './controller-filters';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';

const assigned = controller({ siteId: 2, siteName: 'Mill Lane', instance: 9, zoneId: 1, zoneName: 'Lab', floor: '1' });
const loaded = ControllersApiActions.loadSucceeded({ controllers: [...threeControllers, assigned] });
const changed = (filter: Parameters<typeof ControllersPageActions.filterChanged>[0]['filter']) =>
  ControllersPageActions.filterChanged({ filter });

describe('ControllerFilters', () => {
  it('shows how many controllers there are for every status', async () => {
    const page = await render(ControllerFilters, { actions: [loaded] });

    expect(page.text()).toContain('All (4) Unassigned (3) Assigned (1)');
    expect(page.field('All (4)').checked).toBe(true);
  });

  it('filters by text, status and site', async () => {
    const page = await render(ControllerFilters, { actions: [loaded] });

    await page.type('Search', 'vav');
    expect(page.dispatch).toHaveBeenLastCalledWith(changed({ search: 'vav' }));

    page.field('Unassigned').click();
    expect(page.dispatch).toHaveBeenLastCalledWith(changed({ status: 'unassigned' }));

    const site = page.root.querySelector('select')!;
    expect([...site.options].map((option) => option.text)).toEqual(['All sites', 'Harbour House', 'Mill Lane']);
    site.value = '2';
    site.dispatchEvent(new Event('change'));
    expect(page.dispatch).toHaveBeenLastCalledWith(changed({ siteId: 2 }));
    site.value = '';
    site.dispatchEvent(new Event('change'));
    expect(page.dispatch).toHaveBeenLastCalledWith(changed({ siteId: null }));
  });
});
