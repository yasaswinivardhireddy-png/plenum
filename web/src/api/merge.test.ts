import { describe, expect, it } from 'vitest';
import { makeAlarm } from '../test/fixtures';
import { mergeAlarm } from './merge';
import type { AlarmPage } from './types';

const at = (hour: number) => `2026-03-02T${String(hour).padStart(2, '0')}:00:00Z`;
const alarmAt = (hour: number, values = {}) => makeAlarm({ id: hour, raisedAt: at(hour), ...values });

/** Two pages with the alarms of 12, 11, 10 and 9 o'clock. More pages follow if `next` is set. */
function twoPages(next: string | null): AlarmPage[] {
  return [
    { items: [alarmAt(12), alarmAt(11)], next: 'page-2' },
    { items: [alarmAt(10), alarmAt(9)], next },
  ];
}

const ids = (pages: AlarmPage[]) => pages.map((page) => page.items.map((alarm) => alarm.id));

describe('mergeAlarm', () => {
  it('puts a new alarm at the top', () => {
    const pages = twoPages(null);
    mergeAlarm(pages, alarmAt(13), { state: 'open' });
    expect(ids(pages)).toEqual([[13, 12, 11], [10, 9]]);
  });

  it('replaces an alarm that is already in the list', () => {
    const pages = twoPages(null);
    mergeAlarm(pages, alarmAt(10, { workOrder: 42 }), { state: 'open' });
    expect(ids(pages)).toEqual([[12, 11], [10, 9]]);
    expect(pages[1]?.items[0]?.workOrder).toBe(42);
  });

  it('moves a cleared alarm from the open list to the cleared list', () => {
    const cleared = alarmAt(11, { clearedAt: at(14) });

    const openPages = twoPages(null);
    mergeAlarm(openPages, cleared, { state: 'open' });
    expect(ids(openPages)).toEqual([[12], [10, 9]]);

    const clearedPages: AlarmPage[] = [{ items: [alarmAt(8, { clearedAt: at(9) })], next: null }];
    mergeAlarm(clearedPages, cleared, { state: 'cleared' });
    expect(ids(clearedPages)).toEqual([[11, 8]]);
  });

  it('ignores alarms of other sites and zones', () => {
    const pages = twoPages(null);
    mergeAlarm(pages, alarmAt(13, { siteId: 2 }), { state: 'all', siteId: 1 });
    mergeAlarm(pages, alarmAt(14, { zoneId: 2 }), { state: 'all', zoneId: 1 });
    expect(ids(pages)).toEqual([[12, 11], [10, 9]]);
  });

  it('leaves an older alarm to "Load more" when there are more pages', () => {
    const pages = twoPages('page-3');
    mergeAlarm(pages, alarmAt(8), { state: 'all' });
    expect(ids(pages)).toEqual([[12, 11], [10, 9]]);
  });

  it('adds an older alarm at the end when everything is loaded', () => {
    const pages = twoPages(null);
    mergeAlarm(pages, alarmAt(8), { state: 'all' });
    expect(ids(pages)).toEqual([[12, 11], [10, 9, 8]]);
  });
});
