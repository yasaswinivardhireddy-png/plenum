import { useEffect, useRef } from 'react';
import { useGetAlarmsInfiniteQuery } from '../api/api';
import type { AlarmFilter } from '../api/merge';
import { ActionButton } from '../shared/ActionButton';
import { ErrorNotice } from '../shared/ErrorNotice';
import { Loading } from '../shared/Loading';
import { AlarmItem } from './AlarmItem';
import './AlarmList.scss';

export function AlarmList({ filter, emptyText }: { filter: AlarmFilter; emptyText: string }) {
  const { currentData, error, refetch, hasNextPage, isFetchingNextPage, fetchNextPage } =
    useGetAlarmsInfiniteQuery(filter);
  const alarms = currentData?.pages.flatMap((page) => page.items);
  const count = alarms?.length ?? 0;

  // After "Load more", the focus moves to the first alarm that was added.
  const listRef = useRef<HTMLUListElement>(null);
  const firstNewIndex = useRef<number | null>(null);
  useEffect(() => {
    if (firstNewIndex.current === null || count <= firstNewIndex.current) return;
    listRef.current?.children[firstNewIndex.current]?.querySelector('article')?.focus();
    firstNewIndex.current = null;
  }, [count]);

  function loadMore() {
    firstNewIndex.current = count;
    void fetchNextPage();
  }

  return (
    <>
      {error && <ErrorNotice error={error} onRetry={refetch} />}
      {!alarms && !error && <Loading text="Loading alarms…" />}
      {alarms && count === 0 && <p className="panel">{emptyText}</p>}
      {alarms && count > 0 && (
        <ul className="alarm-list" ref={listRef}>
          {alarms.map((alarm) => (
            <li key={alarm.id}>
              <AlarmItem alarm={alarm} isZoneKnown={filter.zoneId !== undefined} />
            </li>
          ))}
        </ul>
      )}
      {hasNextPage && (
        <ActionButton className="btn btn-outline-primary" busyText={isFetchingNextPage && 'Loading…'} onClick={loadMore}>
          Load more
        </ActionButton>
      )}
    </>
  );
}
