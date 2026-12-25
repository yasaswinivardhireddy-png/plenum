import { describe, expect, it } from 'vitest';
import { makePoint } from '../test/fixtures';
import { zoneState } from './zoneState';

const online = (zoneTemp: number) => ({
  online: true,
  latest: makePoint({ zoneTemp, heatSetpoint: 21, coolSetpoint: 24 }),
});

describe('zoneState', () => {
  it.each([
    [19.9, 'cold'],
    [20, 'ok'], // exactly 1 degree below the heating setpoint
    [22.5, 'ok'],
    [25, 'ok'], // exactly 1 degree above the cooling setpoint
    [25.1, 'warm'],
  ])('is right at %s °C: %s', (temperature, expected) => {
    expect(zoneState(online(temperature))).toBe(expected);
  });

  it('is offline without a connection, whatever the last temperature was', () => {
    expect(zoneState({ ...online(30), online: false })).toBe('off');
  });

  it('is offline when there has never been a reading', () => {
    expect(zoneState({ online: true, latest: null })).toBe('off');
  });
});
