import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';

// The stories of docs/storyboards.md, played in a browser against the whole platform. The tests build on each other:
// first the platform has to see its rooms, then people can work with them.
test.describe.configure({ mode: 'serial' });

const password = process.env.DEMO_PASSWORD ?? '';
const images = '../docs/images';

async function signIn(page: Page, email: string, path = '/') {
  await page.goto(path);
  await page.getByLabel(/e-?mail/i).fill(email);
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
}

async function expectAccessible(page: Page) {
  const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze();
  expect(violations.map(({ id, nodes }) => `${id}: ${nodes[0]?.html}`)).toEqual([]);
}

async function changeSetpoint(page: Page, room: string, heat: string, cool: string, reason: string) {
  await page.getByRole('link', { name: room, exact: true }).click();
  await page.getByRole('button', { name: 'Change setpoint' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Heating').fill(heat);
  await dialog.getByLabel('Cooling').fill(cool);
  await dialog.getByLabel('Reason').fill(reason);
  await expectAccessible(page);
  await dialog.getByRole('button', { name: 'Change setpoint' }).click();
  await expect(dialog.getByText(/Confirmed by the controller in \d+ ms/)).toBeVisible({ timeout: 20_000 });
  return dialog;
}

test.beforeEach(({ page }) => {
  page.on('console', (message) => {
    // A blocked script or style shows up here. It must not go unnoticed.
    if (message.text().includes('Content Security Policy')) throw new Error(message.text());
  });
});

test('An operator makes a room comfortable (storyboard 1)', async ({ page }) => {
  await signIn(page, 'operator@meridian.example');
  await expect(page.getByText('Live', { exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Board room' })).toBeVisible();
  await expect(page.getByText(/No readings yet|Offline/)).toHaveCount(1, { timeout: 60_000 }); // Only in the summary.
  await expectAccessible(page);

  const dialog = await changeSetpoint(page, 'Board room', '20.5', '22.5', 'Visitors at 11');
  await page.screenshot({ path: `${images}/setpoint.png` });
  await dialog.getByRole('button', { name: 'Close' }).click();
  // The new value comes back from the controller itself, through the whole platform and without a reload.
  await expect(page.getByText(/20\.5.*22\.5/).first()).toBeVisible();
  await expectAccessible(page);
});

test('The agent explains an alarm and an operator approves its proposal (storyboard 2)', async ({ page }) => {
  test.setTimeout(300_000);
  await signIn(page, 'operator@meridian.example');
  // 17 degrees are out of reach for this room, so it counts as too warm.
  const dialog = await changeSetpoint(page, 'Open office east', '16', '17', 'Somebody likes it very cold');
  await dialog.getByRole('button', { name: 'Close' }).click();

  await page.getByRole('link', { name: 'Alarms' }).click();
  const alarm = page.getByRole('article').filter({ hasText: 'Open office east' }).first();
  await expect(alarm).toBeVisible({ timeout: 90_000 });
  await page.getByRole('link', { name: 'Overview' }).click();
  await expect(page.getByRole('link', { name: 'Board room' })).toBeVisible();
  await page.screenshot({ path: `${images}/overview.png` });

  await page.getByRole('link', { name: 'Alarms' }).click();
  await alarm.getByRole('button', { name: 'Acknowledge' }).click();
  await expect(alarm.getByText(/by operator@meridian\.example/)).toBeVisible();

  await expect(alarm.getByRole('heading', { name: 'Setpoint out of reach' })).toBeVisible({ timeout: 90_000 });
  await expectAccessible(page);
  await page.screenshot({ path: `${images}/alarm.png` });
  await alarm.getByRole('button', { name: 'Approve' }).click();
  // The room is comfortable again, so the alarm ends by itself and leaves the list of open alarms.
  await expect(alarm).toBeHidden({ timeout: 120_000 });
  await page.getByRole('button', { name: 'Cleared' }).click();
  await expect(alarm.getByText('Approved by operator@meridian.example')).toBeVisible();
});

test('A technician assigns a new controller (storyboard 3)', async ({ page }) => {
  await signIn(page, 'admin@meridian.example', '/console/');
  const row = page.getByRole('row').filter({ hasText: 'VAV-1006' });
  await expect(row).toBeVisible({ timeout: 90_000 });
  await expectAccessible(page);

  await row.getByRole('button', { name: /^Assign/ }).click();
  await page.getByLabel('Zone name').fill('Server room');
  await page.getByLabel('Floor').fill('2');
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(row).toContainText('Server room');
  await expect(row).not.toContainText('Saving');
  await page.screenshot({ path: `${images}/console.png`, fullPage: true });

  await row.getByRole('button', { name: 'Unassign' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Unassign' }).click();
  // The console shows a change before the server has confirmed it.
  await expect(row).not.toContainText(/Server room|Saving/);
});

test('An administrator sees who changed what (storyboard 5)', async ({ page }) => {
  await signIn(page, 'admin@meridian.example');
  await expect(page.getByRole('link', { name: 'Board room' })).toBeVisible();
  await page.goto('/admin/audit');
  const entry = page.getByRole('row').filter({ hasText: 'Visitors at 11' }).first();
  await expect(entry).toContainText('operator@meridian.example');
  await expectAccessible(page);
  await page.getByRole('link', { name: 'Users' }).click();
  await expect(page.getByRole('heading', { name: 'Add a user' })).toBeVisible();
  await expectAccessible(page);
});

test('Another customer sees nothing of all this', async ({ page }) => {
  await signIn(page, 'operator@lakeside.example');
  await expect(page.getByRole('link', { name: 'Ward 3' })).toBeVisible();
  await expect(page.getByText('Board room')).toHaveCount(0);
});
