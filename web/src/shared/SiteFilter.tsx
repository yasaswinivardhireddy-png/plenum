import { useGetSitesQuery } from '../api/api';
import { useAppDispatch, useAppSelector } from '../app/hooks';
import { selectSiteId, siteChosen } from '../app/uiSlice';

export function SiteFilter() {
  const dispatch = useAppDispatch();
  const siteId = useAppSelector(selectSiteId);
  const { data: sites = [] } = useGetSitesQuery();

  return (
    <label className="site-filter">
      <span>Site</span>
      <select
        className="form-select form-select-sm"
        value={siteId ?? ''}
        onChange={(event) => dispatch(siteChosen(event.target.value === '' ? null : Number(event.target.value)))}
      >
        <option value="">All sites</option>
        {sites.map((site) => (
          <option key={site.id} value={site.id}>
            {site.name}, {site.city}
          </option>
        ))}
      </select>
    </label>
  );
}
