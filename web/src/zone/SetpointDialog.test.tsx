import { screen, waitFor, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { fakeApi, problem } from '../test/fakeApi';
import { makeZone, sites } from '../test/fixtures';
import { renderApp } from '../test/renderApp';

const SETPOINT = 'PUT /zones/1/setpoint';
const confirmed = { changeId: 1, status: 'confirmed', heatSetpoint: 21, coolSetpoint: 25.5, roundTripMs: 240 };
const offline = problem(504, 'The gateway is offline. Try again when it is back.');

async function openDialog(answer: unknown = confirmed) {
  const server = fakeApi({
    'GET /zones/1': makeZone(), // heating 21, cooling 24
    'GET /zones/1/telemetry': [],
    'GET /alarms': { items: [], next: null },
    'GET /sites': sites,
    [SETPOINT]: answer,
  });
  const app = renderApp('/zones/1');
  await app.user.click(await screen.findByRole('button', { name: 'Change setpoint' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Change setpoint' }));

  return {
    ...app,
    server,
    dialog,
    keys: () => server.callsTo(SETPOINT).map((call) => call.headers.get('Idempotency-Key')),
    fill: async (label: string, value: string) => {
      await app.user.clear(dialog.getByLabelText(label));
      await app.user.type(dialog.getByLabelText(label), value);
    },
    press: (name: string) => app.user.click(dialog.getByRole('button', { name })),
  };
}

describe('setpoint dialog', () => {
  it('sends the change and shows the confirmation of the controller', async () => {
    const answer = Promise.withResolvers();
    const { dialog, fill, press, server } = await openDialog(() => answer.promise);
    expect(dialog.getByLabelText('Heating (°C)')).toHaveValue(21);

    await fill('Cooling (°C)', '25.5');
    await fill('Reason', ' Fewer people today ');
    await press('Change setpoint');

    expect(dialog.getByRole('status')).toHaveTextContent('Waiting for the controller to confirm');
    answer.resolve(confirmed);
    expect(await dialog.findByText('Confirmed by the controller in 240 ms')).toBeVisible();
    expect(dialog.getByRole('button', { name: 'Close' })).toHaveFocus();

    const [call] = server.callsTo(SETPOINT);
    expect(call?.body).toEqual({ heatSetpoint: 21, coolSetpoint: 25.5, reason: 'Fewer people today' });
    expect(call?.headers.get('Idempotency-Key')).toMatch(/^[\da-f-]{36}$/);

    await press('Close');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    const values = screen.getByRole('region', { name: 'Current values' });
    expect(values).toHaveTextContent('21.0–25.5 °C'); // before the next reading arrives
  });

  it('shows why it failed, and retries with the same key', async () => {
    const { dialog, fill, press, server, keys } = await openDialog(offline);
    await fill('Reason', 'Too cold');
    await press('Change setpoint');
    expect(await dialog.findByRole('alert')).toHaveTextContent('The gateway is offline. Try again when it is back.');

    await press('Retry');
    await waitFor(() => expect(keys()).toHaveLength(2));
    server.routes[SETPOINT] = confirmed;
    await dialog.findByRole('alert');
    await press('Retry');

    expect(await dialog.findByText(/Confirmed by the controller/)).toBeVisible();
    expect(keys()).toHaveLength(3);
    expect(new Set(keys()).size).toBe(1);
  });

  it('uses a new key when the values were edited after a failure', async () => {
    const { dialog, fill, press, server, keys } = await openDialog(offline);
    await fill('Reason', 'Too cold');
    await press('Change setpoint');
    await dialog.findByRole('alert');

    server.routes[SETPOINT] = confirmed;
    await fill('Cooling (°C)', '25.5');
    expect(dialog.queryByRole('alert')).not.toBeInTheDocument();
    await press('Change setpoint');

    expect(await dialog.findByText(/Confirmed by the controller/)).toBeVisible();
    expect(new Set(keys()).size).toBe(2);
  });

  it('checks the values before anything is sent', async () => {
    const { dialog, fill, press, keys } = await openDialog();
    await fill('Heating (°C)', '23.5');
    await fill('Cooling (°C)', '24');
    await press('Change setpoint');

    const cooling = dialog.getByLabelText('Cooling (°C)');
    expect(cooling).toHaveAccessibleDescription('Cooling must start at least 1 °C above heating.');
    expect(cooling).toBeInvalid();
    expect(cooling).toHaveFocus();
    expect(dialog.getByLabelText('Reason')).toHaveAccessibleDescription(/Enter a reason/);
    expect(keys()).toHaveLength(0);

    await fill('Cooling (°C)', '25');
    expect(cooling).toBeValid();
  });

  it('is sent once, however often the button is pressed', async () => {
    const { dialog, fill, user, keys } = await openDialog(() => new Promise(() => {}));
    await fill('Reason', 'Too cold');
    await user.dblClick(dialog.getByRole('button', { name: 'Change setpoint' }));
    await user.click(dialog.getByRole('button', { name: 'Sending…' }));
    expect(keys()).toHaveLength(1);
    expect(dialog.getByRole('button', { name: 'Cancel' })).toBeDisabled();
  });

  it('forgets the input when it is cancelled', async () => {
    const { fill, press, user } = await openDialog();
    await fill('Reason', 'Never mind');
    await press('Cancel');
    await user.click(screen.getByRole('button', { name: 'Change setpoint' }));
    expect(screen.getByLabelText('Reason')).toHaveValue('');
  });
});
