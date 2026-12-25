import { useSearchParams } from 'react-router';
import type { AlarmFilter } from '../api/merge';
import { useAppSelector } from '../app/hooks';
import { selectSiteId } from '../app/uiSlice';
import { Choice } from '../shared/Choice';
import { SiteFilter } from '../shared/SiteFilter';
import { usePageTitle } from '../shared/usePageTitle';
import { AlarmList } from './AlarmList';

const states = [
  { value: 'open', text: 'Open' },
  { value: 'cleared', text: 'Cleared' },
  { value: 'all', text: 'All' },
] as const;

const titles: Record<AlarmFilter['state'], string> = {
  open: 'Open alarms',
  cleared: 'Cleared alarms',
  all: 'All alarms',
};

const emptyTexts: Record<AlarmFilter['state'], string> = {
  open: 'There are no open alarms. All rooms are within their limits.',
  cleared: 'There are no cleared alarms.',
  all: 'There have been no alarms yet.',
};

export function AlarmsPage() {
  usePageTitle('Alarms');
  const siteId = useAppSelector(selectSiteId);
  // The choice is part of the address, so that a link or the Back button shows the same list again.
  const [params, setParams] = useSearchParams();
  const state = states.find(({ value }) => value === params.get('state'))?.value ?? 'open';

  return (
    <>
      <div className="page-header">
        <h1>Alarms</h1>
        <div className="page-header__tools">
          <SiteFilter />
          <Choice label="Show" options={states} value={state} onChange={(value) => setParams({ state: value })} />
        </div>
      </div>
      <h2 className="visually-hidden">{titles[state]}</h2>
      <AlarmList filter={{ state, siteId: siteId ?? undefined }} emptyText={emptyTexts[state]} />
    </>
  );
}
