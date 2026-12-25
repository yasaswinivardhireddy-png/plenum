import { act, cleanup, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { fakeApi, problem } from '../test/fakeApi';
import { FakeConnection } from '../test/fakeConnection';
import { makePoint, makeZone, sites } from '../test/fixtures';
import { renderApp } from '../test/renderApp';

const zones = [
  makeZone({ id: 1, name: 'Meeting room', floor: '2', latest: makePoint({ zoneTemp: 26.2 }), openAlarms: 1 }),
  makeZone({ id: 2, name: 'Lobby', floor: 'Ground floor' }),
  makeZone({ id: 3, name: 'Lab', siteId: 2, siteName: 'Harbour', online: false }),
];

const cardOf = (name: string) => screen.getByRole('link', { name }).closest('li')!;
const summary = () => screen.getByRole('region', { name: 'Summary' });

async function openOverview() {
  const server = fakeApi({ 'GET /zones': zones, 'GET /sites': sites });
  const app = renderApp('/');
  await screen.findByRole('link', { name: 'Lobby' });
  return { ...app, server };
}

describe('overview', () => {
  it('shows each zone with its values and its state in words', async () => {
    await openOverview();
    const card = cardOf('Meeting room');
    for (const text of ['Warm', '26.2 °C', '21.0–24.0 °C', '120 L/s', '1 alarm']) {
      expect(within(card).getByText(text)).toBeVisible();
    }
    expect(within(cardOf('Lobby')).getByText('OK')).toBeVisible();
    expect(within(cardOf('Lab')).getByText('Offline')).toBeVisible();
  });

  it('groups by site and floor', async () => {
    await openOverview();
    const tower = screen.getByRole('region', { name: 'Tower' });
    const floors = within(tower).getAllByRole('heading', { level: 3 });
    expect(floors.map((heading) => heading.textContent)).toEqual(['Floor 2', 'Ground floor']);
    expect(within(tower).queryByRole('link', { name: 'Lab' })).not.toBeInTheDocument();
  });

  it('filters the zones and the summary by site', async () => {
    const { user } = await openOverview();
    expect(summary()).toHaveTextContent('Zones3Comfortable1Too warm1Too cold0Offline1Open alarms1');

    await user.selectOptions(screen.getByLabelText('Site'), 'Harbour, Bristol');
    expect(summary()).toHaveTextContent('Zones1Comfortable0Too warm0Too cold0Offline1Open alarms0');
    expect(screen.queryByRole('link', { name: 'Lobby' })).not.toBeInTheDocument();
  });

  it('switches between cards and a table', async () => {
    const { user } = await openOverview();
    await user.click(screen.getByRole('button', { name: 'Table' }));

    expect(screen.getByRole('button', { name: 'Table', pressed: true })).toBeVisible();
    const row = screen.getByRole('row', { name: /Meeting room/ });
    expect(row).toHaveTextContent(/Warm26\.2.°C21\.0–24\.0.°C120.L\/s1/);
  });

  it('shows live changes and the state of the connection', async () => {
    await openOverview();
    expect(await screen.findByText('Live')).toBeVisible();

    act(() => FakeConnection.latest.send('zones', [{ ...zones[1]!, latest: makePoint({ zoneTemp: 18.4 }) }]));
    expect(await within(cardOf('Lobby')).findByText('Cold')).toBeVisible();
    expect(summary()).toHaveTextContent('Too cold1');

    act(() => FakeConnection.latest.drop());
    expect(await screen.findByText('Reconnecting')).toBeVisible();
  });

  it('says that there are no zones only when that is true', async () => {
    const texts: string[] = [];
    const observer = new MutationObserver((changes) => {
      for (const { addedNodes } of changes) addedNodes.forEach((node) => texts.push(node.textContent ?? ''));
    });
    observer.observe(document.body, { childList: true, subtree: true });

    // The list is drawn after the summary. The text must not be there in between, not even for a moment.
    await openOverview();
    observer.disconnect();
    expect(texts.join()).toContain('Lobby');
    expect(texts.join()).not.toContain('There are no zones');

    cleanup();
    fakeApi({ 'GET /zones': [], 'GET /sites': [] });
    renderApp('/');
    expect(await screen.findByText(/There are no zones here yet/)).toBeVisible();
  });

  it('says what went wrong and loads the zones after "Try again"', async () => {
    const server = fakeApi({ 'GET /zones': problem(503, 'The zones are not available right now.'), 'GET /sites': sites });
    const { user } = renderApp('/');
    expect(await screen.findByRole('alert')).toHaveTextContent('The zones are not available right now.');

    server.routes['GET /zones'] = zones;
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('link', { name: 'Lobby' })).toBeVisible();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });
});
