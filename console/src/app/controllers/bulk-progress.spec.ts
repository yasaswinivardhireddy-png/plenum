import { render } from '../testing/render';
import { controller, row } from '../testing/test-data';
import { BulkProgress } from './bulk-progress';
import { ControllersPageActions } from './controllers.actions';
import { BulkItem } from './controllers.models';

const failed: BulkItem = {
  controller: row(controller()),
  zoneName: 'Room 1',
  floor: '2',
  status: 'failed',
  message: 'Someone else assigned this controller.',
};

describe('BulkProgress', () => {
  it('takes the user to the progress and shows the count while the run lasts', async () => {
    const page = await render(BulkProgress, {
      inputs: { progress: { total: 3, saved: 1, failed: [failed], running: true } },
    });

    expect(page.text()).toContain('1 of 3 saved');
    expect(page.root.querySelector('progress')?.value).toBe(2);
    expect(page.root.querySelectorAll('button')).toHaveLength(0);
    expect(document.activeElement).toBe(page.root.querySelector('h2'));
  });

  it('lists the failures with their reason and offers to try again', async () => {
    const page = await render(BulkProgress, {
      inputs: { progress: { total: 3, saved: 2, failed: [failed], running: false } },
    });

    expect(page.root.querySelector('li')?.textContent).toContain('VAV-1 → Room 1:');
    expect(page.root.querySelector('li')?.textContent).toContain('Someone else assigned this controller.');

    await page.click('Try again');
    expect(page.dispatch).toHaveBeenCalledExactlyOnceWith(ControllersPageActions.bulkRetryClicked());
  });

  it('offers only to close when everything is saved', async () => {
    const page = await render(BulkProgress, {
      inputs: { progress: { total: 3, saved: 3, failed: [], running: false } },
    });
    expect(page.text()).toContain('All controllers are assigned.');
    expect(page.hasButton('Try again')).toBe(false);

    await page.click('Close');
    expect(page.dispatch).toHaveBeenCalledExactlyOnceWith(ControllersPageActions.bulkClosed());
  });
});
