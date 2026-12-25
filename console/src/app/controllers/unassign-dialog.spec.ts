import { render } from '../testing/render';
import { controller, row } from '../testing/test-data';
import { ControllersPageActions } from './controllers.actions';
import { UnassignDialog } from './unassign-dialog';

const assigned = row(controller({ zoneId: 7, zoneName: 'Room 1', floor: '2' }));

describe('UnassignDialog', () => {
  it('says which zone will be removed and offers Cancel first', async () => {
    const page = await render(UnassignDialog, { inputs: { controller: assigned } });

    expect(page.root.querySelector('dialog')?.open).toBe(true);
    expect(page.text()).toContain('Unassign VAV-1? This removes the zone “Room 1” (floor: 2).');
    expect(page.root.querySelector('button')?.textContent).toBe('Cancel');
  });

  it('changes nothing when the user cancels', async () => {
    const page = await render(UnassignDialog, { inputs: { controller: assigned } });
    await page.click('Cancel');

    expect(page.dispatch.mock.calls).toEqual([[ControllersPageActions.dialogClosed()]]);
  });

  it('unassigns the controller only after the confirmation', async () => {
    const page = await render(UnassignDialog, { inputs: { controller: assigned } });
    expect(page.dispatch).not.toHaveBeenCalled();
    await page.click('Unassign');

    expect(page.dispatch.mock.calls).toEqual([
      [ControllersPageActions.unassignConfirmed({ controller: assigned, zoneId: 7 })],
      [ControllersPageActions.dialogClosed()],
    ]);
  });
});
