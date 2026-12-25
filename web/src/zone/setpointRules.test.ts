import { describe, expect, it } from 'vitest';
import { checkSetpoint } from './setpointRules';

const valid = { heat: '21', cool: '23.5', reason: 'Too cold in the morning' };

describe('checkSetpoint', () => {
  it('accepts values inside the limits', () => {
    expect(checkSetpoint(valid)).toEqual({});
    expect(checkSetpoint({ ...valid, heat: '16', cool: '30' })).toEqual({});
  });

  it.each(['', '15.5', '30.5', 'abc'])('rejects "%s" as a temperature', (value) => {
    expect(checkSetpoint({ ...valid, heat: value })).toEqual({ heat: 'Enter a temperature from 16 to 30 °C.' });
    expect(checkSetpoint({ ...valid, cool: value })).toEqual({ cool: 'Enter a temperature from 16 to 30 °C.' });
  });

  it('allows steps of half a degree only', () => {
    expect(checkSetpoint({ ...valid, cool: '23.3' }).cool).toMatch('Use steps of 0.5 °C');
  });

  it('needs at least 1 degree between heating and cooling', () => {
    expect(checkSetpoint({ ...valid, heat: '22', cool: '23' })).toEqual({});
    expect(checkSetpoint({ ...valid, heat: '22.5', cool: '23' }).cool).toMatch('at least 1 °C above heating');
    expect(checkSetpoint({ ...valid, heat: '25', cool: '22' }).cool).toMatch('at least 1 °C above heating');
  });

  it('needs a reason that is more than spaces', () => {
    expect(checkSetpoint({ ...valid, reason: '   ' }).reason).toMatch('Enter a reason');
  });
});
