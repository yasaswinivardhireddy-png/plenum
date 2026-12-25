import { render } from '../testing/render';
import { row, threeControllers } from '../testing/test-data';
import { BulkDialog } from './bulk-dialog';
import { ControllersPageActions } from './controllers.actions';

const controllers = threeControllers.map((data) => row(data));

async function open() {
  const page = await render(BulkDialog, { inputs: { controllers } });
  return { ...page, preview: () => [...page.root.querySelectorAll('li')].map((item) => item.textContent?.trim()) };
}

describe('BulkDialog', () => {
  it('shows every name before anything is saved, and follows the pattern and the first number', async () => {
    const page = await open();
    expect(page.preview()).toEqual(['VAV-1 → Room 1', 'VAV-2 → Room 2', 'VAV-3 → Room 3']);

    await page.type('Name pattern', 'Office {n} North');
    await page.type('First number', '12');
    expect(page.preview()).toEqual(['VAV-1 → Office 12 North', 'VAV-2 → Office 13 North', 'VAV-3 → Office 14 North']);
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('does not save without a floor, without {n} or without a whole number', async () => {
    const page = await open();
    await page.type('Name pattern', 'Room');
    await page.type('First number', '1.5');
    await page.click('Assign');

    expect(page.text()).toContain('Fill in this field.');
    expect(page.text()).toContain('Write {n} where the number belongs, for example Room {n}.');
    expect(page.text()).toContain('Enter a whole number, for example 1.');
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('starts the assignment with the names from the preview, and closes', async () => {
    const page = await open();
    await page.type('Floor', '2');
    await page.click('Assign');

    expect(page.dispatch.mock.calls).toEqual([
      [
        ControllersPageActions.bulkAssignSubmitted({
          drafts: controllers.map((item, index) => ({ controller: item, zoneName: `Room ${index + 1}`, floor: '2' })),
        }),
      ],
      [ControllersPageActions.dialogClosed()],
    ]);
  });
});
