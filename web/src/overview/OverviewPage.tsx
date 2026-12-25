import { useDeferredValue } from 'react';
import { useGetZonesQuery } from '../api/api';
import { useAppDispatch, useAppSelector } from '../app/hooks';
import { layoutChosen, selectLayout } from '../app/uiSlice';
import { Choice } from '../shared/Choice';
import { ErrorNotice } from '../shared/ErrorNotice';
import { Loading } from '../shared/Loading';
import { SiteFilter } from '../shared/SiteFilter';
import { usePageTitle } from '../shared/usePageTitle';
import { selectSiteGroups, selectSummary } from './overviewSelectors';
import { SiteSection } from './SiteSection';
import { SummaryPanel } from './SummaryPanel';

const layouts = [
  { value: 'cards', text: 'Cards' },
  { value: 'table', text: 'Table' },
] as const;

export function OverviewPage() {
  usePageTitle('Overview');
  const dispatch = useAppDispatch();
  const { data, isLoading, error, refetch } = useGetZonesQuery();
  const layout = useAppSelector(selectLayout);
  const summary = useAppSelector(selectSummary);
  const sites = useAppSelector(selectSiteGroups);

  // Drawing hundreds of zones takes a moment. The buttons and the summary answer at once, and the list follows.
  const listLayout = useDeferredValue(layout);
  const listSites = useDeferredValue(sites);

  return (
    <>
      <div className="page-header">
        <h1>Overview</h1>
        <div className="page-header__tools">
          <SiteFilter />
          <Choice label="Layout" options={layouts} value={layout} onChange={(value) => dispatch(layoutChosen(value))} />
        </div>
      </div>

      {error && <ErrorNotice error={error} onRetry={refetch} />}
      {isLoading && <Loading text="Loading zones…" />}
      {data && <SummaryPanel summary={summary} />}
      {data && sites.length === 0 && (
        <p>There are no zones here yet. An administrator can add them in the commissioning console.</p>
      )}
      {listSites.map((site) => (
        <SiteSection key={site.id} site={site} layout={listLayout} />
      ))}
    </>
  );
}
