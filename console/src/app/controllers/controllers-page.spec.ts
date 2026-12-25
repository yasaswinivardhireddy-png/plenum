import { GatewaysApiActions } from '../gateways/gateways.actions';
import { render } from '../testing/render';
import { row, threeControllers } from '../testing/test-data';
import { ControllersPage } from './controllers-page';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';

const loaded = ControllersApiActions.loadSucceeded({ controllers: threeControllers });

describe('ControllersPage', () => {
  it('starts the polling when it opens and stops it when it closes', async () => {
    const page = await render(ControllersPage);
    expect(page.dispatch.mock.calls).toEqual([[ControllersPageActions.opened()]]);

    page.fixture.destroy();
    expect(page.dispatch).toHaveBeenLastCalledWith(ControllersPageActions.closed());
  });

  it('shows one message when neither list can be loaded, and keeps the controllers on the page', async () => {
    const message = 'The server did not answer.';
    const page = await render(ControllersPage, {
      actions: [loaded, ControllersApiActions.loadFailed({ message }), GatewaysApiActions.loadFailed({ message })],
    });

    expect(page.root.querySelectorAll('[role="alert"]')).toHaveLength(1);
    expect(page.text()).toContain(`This page is not up to date. ${message}`);
    expect(page.text()).toContain('Showing 3 of 3 controllers.');
  });

  it('shows the dialog that the user has opened and removes it when it closes', async () => {
    const page = await render(ControllersPage, { actions: [loaded] });
    await page.click('Assign VAV-2');
    expect(page.root.querySelector('dialog h2')?.textContent).toBe('Assign VAV-2');

    await page.click('Cancel');
    expect(page.root.querySelector('dialog')).toBeNull();
  });

  it('shows the progress of a bulk assignment', async () => {
    const drafts = threeControllers.map((data) => ({ controller: row(data), zoneName: 'Room', floor: '2' }));
    const page = await render(ControllersPage, {
      actions: [loaded, ControllersPageActions.bulkAssignSubmitted({ drafts })],
    });

    expect(page.text()).toContain('0 of 3 saved');
  });
});
