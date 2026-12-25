import { render } from '../testing/render';
import { controller, row, threeControllers } from '../testing/test-data';
import { ControllerTable } from './controller-table';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';

const assigned = controller({ instance: 104, name: 'VAV-24', zoneId: 7, zoneName: 'Room 24', floor: '2' });
const loaded = ControllersApiActions.loadSucceeded({ controllers: [...threeControllers, assigned] });
const first = row(threeControllers[0]);
const assignFirst = ControllersPageActions.assignSubmitted({ controller: first, zoneName: 'Room 1', floor: '2' });

describe('ControllerTable', () => {
  it('offers the selection only for unassigned controllers', async () => {
    const page = await render(ControllerTable, { actions: [loaded] });

    expect([...page.root.querySelectorAll('input')].map((box) => box.getAttribute('aria-label'))).toEqual([
      'Select VAV-1',
      'Select VAV-2',
      'Select VAV-3',
    ]);
  });

  it('selects only the unassigned controllers that the filters show', async () => {
    // Shows VAV-2 (unassigned) and VAV-24 (assigned).
    const search = ControllersPageActions.filterChanged({ filter: { search: 'vav-2' } });
    const page = await render(ControllerTable, { actions: [loaded, search] });
    await page.click('Select all unassigned');

    expect(page.dispatch).toHaveBeenCalledExactlyOnceWith(
      ControllersPageActions.selectionChanged({ controllerIds: ['gw-1/102'], selected: true }),
    );
    expect(page.text()).toContain('Selected: 1.');
  });

  it('does not select a controller while its zone is still being removed', async () => {
    const unassign = ControllersPageActions.unassignConfirmed({ controller: row(assigned), zoneId: 7 });
    const page = await render(ControllerTable, { actions: [loaded, unassign] });
    await page.click('Select all unassigned');

    expect(page.text()).toContain('Selected: 3.');
    expect(page.root.querySelectorAll('input')).toHaveLength(3);
  });

  it('opens the bulk dialog with the selected controllers', async () => {
    const page = await render(ControllerTable, { actions: [loaded] });
    expect(page.hasButton('Assign selected')).toBe(false);
    page.root.querySelectorAll('input').forEach((box, index) => index < 2 && box.click());
    await page.fixture.whenStable();
    await page.click('Assign selected (2)');

    expect(page.dispatch).toHaveBeenLastCalledWith(
      ControllersPageActions.dialogOpened({
        dialog: {
          kind: 'bulk',
          controllers: threeControllers.slice(0, 2).map((data) => row(data, { selected: true })),
        },
      }),
    );
  });

  it('opens the dialogs of a row', async () => {
    const page = await render(ControllerTable, { actions: [loaded] });

    await page.click('Assign VAV-1');
    expect(page.dispatch).toHaveBeenLastCalledWith(
      ControllersPageActions.dialogOpened({ dialog: { kind: 'zone', controller: first } }),
    );
    await page.click('Unassign VAV-24');
    expect(page.dispatch).toHaveBeenLastCalledWith(
      ControllersPageActions.dialogOpened({ dialog: { kind: 'unassign', controller: row(assigned) } }),
    );
  });

  it('accepts no second change while a controller is being saved', async () => {
    const page = await render(ControllerTable, { actions: [loaded, assignFirst] });
    expect(page.text()).toContain('Room 1 Floor: 2 Saving…');
    expect(page.button('Rename VAV-1').getAttribute('aria-disabled')).toBe('true');

    await page.click('Rename VAV-1');
    await page.click('Unassign VAV-1');
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('explains a failed change in the row until the user dismisses the message', async () => {
    const message = 'Someone else assigned this controller.';
    const failed = ControllersApiActions.saveFailed({ controllerId: first.id, message });
    const page = await render(ControllerTable, { actions: [loaded, assignFirst, failed] });
    expect(page.root.querySelector('[role="alert"]')?.textContent).toContain('“Room 1” was not saved.');
    expect(page.root.querySelector('[role="alert"]')?.textContent).toContain(message);

    await page.click('Dismiss');
    expect(page.root.querySelector('[role="alert"]')).toBeNull();
  });

  it('says what to do when the list is empty', async () => {
    const nothingMatches = ControllersPageActions.filterChanged({ filter: { search: 'boiler' } });
    const page = await render(ControllerTable, { actions: [loaded, nothingMatches] });
    expect(page.text()).toContain('No controller matches. Change the search text or the filters.');

    page.store.dispatch(ControllersApiActions.loadSucceeded({ controllers: [] }));
    await page.fixture.whenStable();
    expect(page.text()).toContain('No controllers found yet.');
  });
});
