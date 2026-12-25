import { render } from '../testing/render';
import { controller, row } from '../testing/test-data';
import { ControllersPageActions } from './controllers.actions';
import { ZoneDialog } from './zone-dialog';

const unassigned = row(controller());
const assigned = row(controller({ zoneId: 7, zoneName: 'Room 1', floor: '2' }));

describe('ZoneDialog', () => {
  it('opens at once', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: unassigned } });

    expect(page.root.querySelector('dialog')?.open).toBe(true);
    expect(page.root.querySelector('h2')?.textContent).toBe('Assign VAV-1');
  });

  it('does not save without a name and a floor, and spaces do not count', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: unassigned } });
    await page.type('Zone name', '   ');
    await page.click('Save');

    expect(page.text().match(/Fill in this field\./g)).toHaveLength(2);
    expect(page.root.querySelector('dialog')?.open).toBe(true);
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('does not save a name that is too long', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: unassigned } });
    await page.type('Zone name', 'x'.repeat(101));
    await page.type('Floor', '2');
    await page.click('Save');

    expect(page.text()).toContain('Use at most 100 characters.');
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('assigns an unassigned controller without the outer spaces, and closes', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: unassigned } });
    await page.type('Zone name', ' Room 1 ');
    await page.type('Floor', ' 2 ');
    await page.click('Save');

    expect(page.dispatch.mock.calls).toEqual([
      [ControllersPageActions.assignSubmitted({ controller: unassigned, zoneName: 'Room 1', floor: '2' })],
      [ControllersPageActions.dialogClosed()],
    ]);
  });

  it('starts with the current values and renames the zone of an assigned controller', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: assigned } });
    expect(page.field('Zone name').value).toBe('Room 1');
    expect(page.field('Floor').value).toBe('2');

    await page.type('Zone name', 'Office');
    await page.click('Save');

    expect(page.dispatch).toHaveBeenCalledWith(
      ControllersPageActions.renameSubmitted({ controller: assigned, zoneId: 7, zoneName: 'Office', floor: '2' }),
    );
  });

  it('starts with the last input after a failed save, so nobody has to type it again', async () => {
    const failed = { message: 'The name is used twice.', zoneName: 'Room 9', floor: '4' };
    const page = await render(ZoneDialog, { inputs: { controller: row(controller(), { failed }) } });

    expect(page.text()).toContain('The name is used twice.');
    expect(page.field('Zone name').value).toBe('Room 9');
    expect(page.field('Floor').value).toBe('4');
  });

  it('changes nothing when the user cancels', async () => {
    const page = await render(ZoneDialog, { inputs: { controller: unassigned } });
    await page.type('Zone name', 'Room 1');
    await page.click('Cancel');

    expect(page.dispatch.mock.calls).toEqual([[ControllersPageActions.dialogClosed()]]);
  });
});
