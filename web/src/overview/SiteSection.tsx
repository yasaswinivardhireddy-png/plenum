import { memo } from 'react';
import type { Layout } from '../app/uiSlice';
import { formatFloor } from '../shared/format';
import type { SiteGroup } from './overviewSelectors';
import { ZoneCard } from './ZoneCard';
import { ZoneTable } from './ZoneTable';
import './SiteSection.scss';

interface Props {
  site: SiteGroup;
  layout: Layout;
}

/** Memoised, so that the page can draw its buttons and its summary again without the list. */
export const SiteSection = memo(function SiteSection({ site, layout }: Props) {
  const { ok, zones } = site.summary;
  return (
    <section className="site-section" aria-labelledby={`site-${site.id}`}>
      <header className="site-section__header">
        <h2 id={`site-${site.id}`}>{site.name}</h2>
        <p>
          {ok} of {zones} zones comfortable
        </p>
      </header>

      {layout === 'table' ? (
        <ZoneTable site={site} />
      ) : (
        site.floors.map(({ floor, zones: floorZones }) => (
          <div key={floor} className="site-section__floor">
            <h3>{formatFloor(floor)}</h3>
            <ul className="zone-cards">
              {floorZones.map((zone) => (
                <ZoneCard key={zone.id} zone={zone} />
              ))}
            </ul>
          </div>
        ))
      )}
    </section>
  );
});
