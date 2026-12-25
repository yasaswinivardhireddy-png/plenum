import { fireEvent, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { Role, Zone } from '../api/types';
import { formatTime } from '../shared/format';
import { fakeApi, problem } from '../test/fakeApi';
import { makePoint, makeSession, makeZone, sites } from '../test/fixtures';
import { renderApp } from '../test/renderApp';

const HOUR = 3_600_000;
const hoursAgo = (hours: number) => new Date(Date.now() - hours * HOUR).toISOString();

// Seven readings, one per hour. The temperature is 20, 21, ... 26 °C.
const points = Array.from({ length: 7 }, (_, index) =>
  makePoint({ at: hoursAgo(6 - index), zoneTemp: 20 + index, airflow: 100 + 10 * index }),
);

async function openZone({ role = 'Operator', zone = makeZone() }: { role?: Role; zone?: Zone } = {}) {
  const server = fakeApi({
    'GET /zones/1': zone,
    'GET /zones/1/telemetry': points,
    'GET /alarms': { items: [], next: null },
    'GET /sites': sites,
  });
  const app = renderApp('/zones/1', makeSession(role));
  const chart = await screen.findByRole('slider', { name: /Temperature and airflow/ });
  return { ...app, server, chart };
}

const reading = () => screen.getByText(/^(Latest|Time)$/).closest('dl');

describe('zone page', () => {
  it('shows the current values', async () => {
    await openZone();
    const values = screen.getByRole('region', { name: 'Current values' });
    expect(values).toHaveTextContent('Temperature22.0 °C');
    expect(values).toHaveTextContent('Damper open40%');
    expect(values).toHaveTextContent('RoomOccupied');
  });

  it('offers setpoint changes to operators and administrators only', async () => {
    await openZone({ role: 'Admin' });
    expect(screen.getByRole('button', { name: 'Change setpoint' })).toBeVisible();
  });

  it('has no action for viewers', async () => {
    await openZone({ role: 'Viewer' });
    expect(screen.queryByRole('button', { name: 'Change setpoint' })).not.toBeInTheDocument();
  });

  it('says so when the controller is offline', async () => {
    await openZone({ zone: makeZone({ online: false, lastSeen: '2026-03-02T08:15:00Z' }) });
    expect(screen.getByText(/controller of this zone is offline/)).toHaveTextContent('last seen on 2 Mar, 08:15');
  });

  it('explains when the zone does not exist', async () => {
    fakeApi({ 'GET /zones/9': problem(404, 'This zone does not exist.'), 'GET /sites': sites });
    renderApp('/zones/9');
    expect(await screen.findByRole('alert')).toHaveTextContent('This zone does not exist.');
    expect(screen.getByRole('link', { name: 'Go to the overview' })).toBeVisible();
  });
});

describe('chart', () => {
  it('starts with the latest reading', async () => {
    const { chart } = await openZone();
    expect(reading()).toHaveTextContent(`Latest${formatTime(points[6]!.at)}Temperature26.0 °C`);
    expect(chart).toHaveAttribute('aria-valuenow', '6');
  });

  it('can be read with the arrow keys', async () => {
    const { user, chart } = await openZone();
    chart.focus();

    await user.keyboard('{ArrowLeft}{ArrowLeft}');
    expect(reading()).toHaveTextContent('Temperature24.0 °CSetpoint range21.0–24.0 °CAirflow140 L/s');
    expect(chart).toHaveAttribute(
      'aria-valuetext',
      `${formatTime(points[4]!.at)}, temperature 24.0\u00a0°C, setpoint range 21.0–24.0\u00a0°C, airflow 140\u00a0L/s`,
    );

    await user.keyboard('{Home}{ArrowLeft}');
    expect(reading()).toHaveTextContent('Temperature20.0 °C');
    await user.keyboard('{PageUp}');
    expect(reading()).toHaveTextContent('Temperature26.0 °C');
  });

  it('shows the reading under the mouse, and the latest one when the mouse leaves', async () => {
    const { chart } = await openZone();
    // Without a layout the chart is 800 pixels wide, and its time axis goes from 40 to 780.
    fireEvent.pointerMove(chart, { clientX: 40 + 740 / 2, pointerType: 'mouse' });
    expect(reading()).toHaveTextContent('Temperature23.0 °C');
    fireEvent.pointerLeave(chart, { pointerType: 'mouse' });
    expect(reading()).toHaveTextContent('LatestTemperature26.0 °C'.replace('Latest', `Latest${formatTime(points[6]!.at)}`));
  });

  it('draws temperatures at their height', async () => {
    const { chart } = await openZone();
    const line = chart.querySelector('.chart-drawing__temperature')!.getAttribute('d')!;
    const heights = line.split('L')[1]!.split(' ').map((point) => Number(point.split(',')[1]));
    // The axis goes from 20 °C at 212 px to 26 °C at 28 px.
    expect(heights).toHaveLength(7);
    expect([heights[0], heights[3], heights[6]]).toEqual([212, 120, 28]);
  });

  it('asks for the chosen time range', async () => {
    const { user, server } = await openZone();
    await user.click(screen.getByRole('button', { name: '24 h' }));
    await screen.findByRole('slider', { name: /last 24 h/ });

    const { query } = server.callsTo('GET /zones/1/telemetry').at(-1)!;
    expect(Date.parse(query.get('to')!) - Date.parse(query.get('from')!)).toBe(24 * HOUR);
    expect(query.get('points')).toBe('240');
  });

  it('has the same readings as a table', async () => {
    const { user } = await openZone();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    const rows = within(screen.getByRole('table')).getAllByRole('row');
    expect(rows).toHaveLength(1 + points.length);
    expect(rows[1]).toHaveTextContent('26.0 °C'); // newest first
    expect(screen.queryByRole('slider')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show as chart' }));
    expect(screen.getByRole('slider')).toBeVisible();
  });
});
