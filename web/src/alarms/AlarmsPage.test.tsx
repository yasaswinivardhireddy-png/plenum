import { act, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { Alarm, Role } from '../api/types';
import { fakeApi, problem } from '../test/fakeApi';
import { FakeConnection } from '../test/fakeConnection';
import { diagnosis, makeAlarm, makeSession, proposal, sites } from '../test/fixtures';
import { renderApp } from '../test/renderApp';

const ACKNOWLEDGE = 'POST /alarms/7/acknowledge';
const full = makeAlarm({ diagnosis, proposal });

const item = (name: string | RegExp) => within(screen.getByRole('article', { name }));

async function openAlarms(alarms: Alarm[] = [full], role: Role = 'Operator', path = '/alarms') {
  const server = fakeApi({ 'GET /alarms': { items: alarms, next: null }, 'GET /sites': sites });
  const app = renderApp(path, makeSession(role));
  await screen.findAllByRole('article');
  return { ...app, server };
}

describe('alarm list', () => {
  it('shows open alarms first and can show the others', async () => {
    const { user, server } = await openAlarms();
    expect(server.callsTo('GET /alarms')[0]?.query.get('state')).toBe('open');

    server.routes['GET /alarms'] = { items: [], next: null };
    await user.click(screen.getByRole('button', { name: 'Cleared' }));
    expect(await screen.findByText('There are no cleared alarms.')).toBeVisible();
    expect(server.callsTo('GET /alarms').at(-1)?.query.get('state')).toBe('cleared');
  });

  it('takes the state from the address and the site from the filter', async () => {
    const { user, server } = await openAlarms([full], 'Operator', '/alarms?state=all');
    await user.selectOptions(screen.getByLabelText('Site'), 'Tower, Leeds');
    await screen.findAllByRole('article');
    const { query } = server.callsTo('GET /alarms').at(-1)!;
    expect([query.get('state'), query.get('siteId')]).toEqual(['all', '1']);
  });

  it('loads page after page and moves the focus to the first new alarm', async () => {
    const pages: Record<string, unknown> = {
      first: { items: [makeAlarm({ id: 9, zoneName: 'A' }), makeAlarm({ id: 8, zoneName: 'B' })], next: 'c1' },
      c1: { items: [makeAlarm({ id: 7, zoneName: 'C' }), makeAlarm({ id: 6, zoneName: 'D' })], next: null },
    };
    const server = fakeApi({
      'GET /alarms': ({ query }: { query: URLSearchParams }) => pages[query.get('cursor') ?? 'first'],
      'GET /sites': sites,
    });
    const { user } = renderApp('/alarms');
    await user.click(await screen.findByRole('button', { name: 'Load more' }));

    expect(await screen.findByRole('article', { name: 'Too warm in C' })).toHaveFocus();
    expect(screen.getAllByRole('article')).toHaveLength(4);
    expect(server.callsTo('GET /alarms').at(-1)?.query.get('cursor')).toBe('c1');
    expect(screen.queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument();
  });

  it('shows a new alarm as soon as the hub sends it', async () => {
    await openAlarms();
    act(() => FakeConnection.latest.send('alarm', makeAlarm({ id: 8, zoneName: 'Lab', raisedAt: '2026-03-02T11:00:00Z' })));
    await screen.findByRole('article', { name: 'Too warm in Lab' });
    const titles = screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent);
    expect(titles).toEqual(['Too warm in Lab', 'Too warm in Room 1']);
  });
});

describe('AI diagnosis', () => {
  it('is labelled as AI-generated and shows cause, confidence and evidence', async () => {
    await openAlarms();
    const alarm = item(/Room 1/);
    expect(alarm.getByText(/AI-generated diagnosis/)).toBeVisible();
    for (const text of ['The damper is stuck', '86% confidence', diagnosis.summary, ...diagnosis.evidence]) {
      expect(alarm.getByText(text)).toBeVisible();
    }
  });
});

describe('roles', () => {
  const buttons = ['Acknowledge', 'Create work order', 'Approve', 'Reject'];

  it.each<Role>(['Operator', 'Admin'])('%s has all actions', async (role) => {
    await openAlarms([full], role);
    for (const name of buttons) expect(screen.getByRole('button', { name })).toBeVisible();
  });

  it('Viewer sees everything but has no actions', async () => {
    await openAlarms([full], 'Viewer');
    for (const name of buttons) expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    expect(screen.getByText(/Change the setpoint range to 22\.0–24\.0/)).toBeVisible();
    expect(screen.getByText('Waiting for an operator')).toBeVisible();
  });
});

describe('acknowledge', () => {
  it('is shown at once, and the focus stays in the alarm', async () => {
    const { user, server } = await openAlarms();
    const answer = Promise.withResolvers();
    server.routes[ACKNOWLEDGE] = () => answer.promise;
    await user.click(screen.getByRole('button', { name: 'Acknowledge' }));

    expect(await screen.findByText(/by Olga Berg/)).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Acknowledge' })).not.toBeInTheDocument();
    expect(screen.getByRole('article', { name: /Room 1/ })).toHaveFocus();

    answer.resolve({ ...full, acknowledgedBy: 'olga@meridian.example', acknowledgedAt: '2026-03-02T09:30:00Z' });
    expect(await screen.findByText(/09:30 by olga@meridian.example/)).toBeVisible();
  });

  it('is taken back when the server refuses it, even if the list has moved on', async () => {
    const { user, server } = await openAlarms();
    const answer = Promise.withResolvers();
    server.routes[ACKNOWLEDGE] = () => answer.promise;
    await user.click(screen.getByRole('button', { name: 'Acknowledge' }));

    // Another alarm takes the first place in the list before the answer arrives.
    const other = makeAlarm({
      id: 8,
      zoneName: 'Lab',
      raisedAt: '2026-03-02T11:00:00Z',
      acknowledgedBy: 'Ben',
      acknowledgedAt: '2026-03-02T11:01:00Z',
    });
    act(() => FakeConnection.latest.send('alarm', other));
    await screen.findByRole('article', { name: /Lab/ });
    answer.resolve(problem(503, 'The alarm could not be saved.'));

    const alarm = item(/Room 1/);
    expect(await alarm.findByRole('alert')).toHaveTextContent('The alarm could not be saved.');
    expect(alarm.getByRole('button', { name: 'Acknowledge' })).toBeVisible();
    expect(alarm.queryByText(/by Olga Berg/)).not.toBeInTheDocument();
    expect(item(/Lab/).getByText(/by Ben/)).toBeVisible();
  });
});

describe('work order', () => {
  it('is created and linked', async () => {
    const { user, server } = await openAlarms();
    server.routes['POST /alarms/7/work-order'] = { ...full, workOrder: 1042 };
    await user.click(screen.getByRole('button', { name: 'Create work order' }));
    expect(await screen.findByRole('link', { name: 'Number 1042' })).toHaveAttribute(
      'href',
      '/workorders/WorkOrder.aspx?number=1042',
    );
    expect(screen.queryByRole('button', { name: 'Create work order' })).not.toBeInTheDocument();
  });

  it('can be tried again when the other system is not available', async () => {
    const { user, server } = await openAlarms();
    server.routes['POST /alarms/7/work-order'] = problem(503, 'The work-order system is not available.');
    await user.click(screen.getByRole('button', { name: 'Create work order' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The work-order system is not available.');
    expect(screen.getByRole('button', { name: 'Create work order' })).toBeEnabled();
  });
});

describe('proposal', () => {
  it.each([
    ['Approve', 'approved', 'Approved by Olga Berg'],
    ['Reject', 'rejected', 'Rejected by Olga Berg'],
  ] as const)('"%s" is sent and the decision is shown', async (button, status, text) => {
    const { user, server } = await openAlarms();
    const route = `POST /proposals/70/${button.toLowerCase()}`;
    server.routes[route] = { ...full, proposal: { ...proposal, status, decidedBy: 'Olga Berg' } };
    await user.click(screen.getByRole('button', { name: button }));

    expect(await screen.findByText(text)).toBeVisible();
    expect(server.callsTo(route)).toHaveLength(1);
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
  });

  it('stays open when the controller cannot be reached', async () => {
    const { user, server } = await openAlarms();
    server.routes['POST /proposals/70/approve'] = problem(504, 'The gateway is offline.');
    await user.click(screen.getByRole('button', { name: 'Approve' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The gateway is offline.');
    expect(screen.getByRole('button', { name: 'Approve' })).toBeEnabled();
  });
});
