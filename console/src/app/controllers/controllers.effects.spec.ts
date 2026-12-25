import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideEffects } from '@ngrx/effects';
import { Store, provideState, provideStore } from '@ngrx/store';
import { SessionActions } from '../session/session.actions';
import { controller, row, threeControllers } from '../testing/test-data';
import { ControllersPageActions } from './controllers.actions';
import * as controllersEffects from './controllers.effects';
import { controllersFeature } from './controllers.reducer';
import { selectBulkProgress, selectVisible } from './controllers.selectors';

const LIST = '/api/v1/controllers';
const ZONES = '/api/v1/zones';

describe('controllers effects', () => {
  let store: Store;
  let http: HttpTestingController;

  const rows = () => store.selectSignal(selectVisible)();
  const problem = (status: number) => ({ status, statusText: 'Error' });

  /** Opens the page and answers the first request. */
  function openPage(controllers = threeControllers) {
    store.dispatch(ControllersPageActions.opened());
    vi.advanceTimersByTime(0);
    http.expectOne(LIST).flush(controllers);
  }

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideStore(),
        provideState(controllersFeature),
        provideEffects(controllersEffects),
      ],
    });
    store = TestBed.inject(Store);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  describe('polling', () => {
    it('loads at once and then every 5 seconds, so new controllers appear', () => {
      openPage(threeControllers.slice(0, 2));
      expect(rows()).toHaveLength(2);

      vi.advanceTimersByTime(4999);
      http.expectNone(LIST);
      vi.advanceTimersByTime(1);
      http.expectOne(LIST).flush(threeControllers);

      expect(rows()).toHaveLength(3);
    });

    it('stops when the page is closed and cancels the request that is on its way', () => {
      openPage();
      vi.advanceTimersByTime(5000);
      const pending = http.expectOne(LIST);

      store.dispatch(ControllersPageActions.closed());

      expect(pending.cancelled).toBe(true);
      vi.advanceTimersByTime(60_000);
      http.expectNone(LIST);
    });

    it('sends no second request while the first one has no answer', () => {
      store.dispatch(ControllersPageActions.opened());
      vi.advanceTimersByTime(12_000);

      http.expectOne(LIST).flush(threeControllers);
    });

    it('reports an error and tries again', () => {
      openPage();
      vi.advanceTimersByTime(5000);
      http.expectOne(LIST).error(new ProgressEvent('error'));
      expect(store.selectSignal(controllersFeature.selectError)()).toContain('The server did not answer.');

      vi.advanceTimersByTime(5000);
      http.expectOne(LIST).flush(threeControllers);
      expect(store.selectSignal(controllersFeature.selectError)()).toBeNull();
    });

    it('drops a list that was requested before a save has finished', () => {
      openPage();
      store.dispatch(
        ControllersPageActions.assignSubmitted({
          controller: row(threeControllers[0]),
          zoneName: 'Room 1',
          floor: '2',
        }),
      );
      vi.advanceTimersByTime(5000);
      const outdated = http.expectOne(LIST);

      http.expectOne(ZONES).flush({ id: 1, name: 'Room 1', floor: '2' });
      expect(outdated.cancelled).toBe(true);
      expect(rows()[0].zoneName).toBe('Room 1');

      vi.advanceTimersByTime(1000);
      http.expectOne(LIST);
    });
  });

  describe('a single change', () => {
    it('creates a zone', () => {
      openPage();
      store.dispatch(
        ControllersPageActions.assignSubmitted({
          controller: row(threeControllers[0]),
          zoneName: 'Room 1',
          floor: '2',
        }),
      );

      const request = http.expectOne({ method: 'POST', url: ZONES });
      expect(request.request.body).toEqual({ gatewayId: 'gw-1', controller: 101, name: 'Room 1', floor: '2' });
      request.flush({ id: 7, name: 'Room 1', floor: '2' });

      expect(rows()[0]).toMatchObject({ zoneId: 7, zoneName: 'Room 1', rollback: null });
    });

    it.each([
      [409, 'Zone Lab uses it.', 'Someone else assigned this controller. Zone Lab uses it.'],
      [422, 'The name is too long.', 'The name is too long.'],
    ])('undoes the change and explains status %i', (status, detail, message) => {
      openPage();
      store.dispatch(
        ControllersPageActions.assignSubmitted({
          controller: row(threeControllers[0]),
          zoneName: 'Room 1',
          floor: '2',
        }),
      );
      http.expectOne(ZONES).flush({ detail }, problem(status));

      expect(rows()[0].zoneName).toBeNull();
      expect(rows()[0].failed?.message).toBe(message);
    });

    it('renames a zone', () => {
      const assigned = controller({ zoneId: 7, zoneName: 'Room 1', floor: '2' });
      openPage([assigned]);
      store.dispatch(
        ControllersPageActions.renameSubmitted({
          controller: row(assigned),
          zoneId: 7,
          zoneName: 'Office',
          floor: '3',
        }),
      );

      const request = http.expectOne({ method: 'PATCH', url: `${ZONES}/7` });
      expect(request.request.body).toEqual({ name: 'Office', floor: '3' });
      request.flush({ id: 7, name: 'Office', floor: '3' });

      expect(rows()[0]).toMatchObject({ zoneId: 7, zoneName: 'Office', floor: '3', rollback: null });
    });

    it('deletes the zone to unassign a controller', () => {
      const assigned = controller({ zoneId: 7, zoneName: 'Room 1', floor: '2' });
      openPage([assigned]);
      store.dispatch(ControllersPageActions.unassignConfirmed({ controller: row(assigned), zoneId: 7 }));

      http.expectOne({ method: 'DELETE', url: `${ZONES}/7` }).flush(null, { status: 204, statusText: 'No Content' });

      expect(rows()[0]).toMatchObject({ zoneId: null, zoneName: null, rollback: null });
    });
  });

  describe('bulk assignment', () => {
    const drafts = threeControllers.map((data, index) => ({
      controller: row(data),
      zoneName: `Room ${index + 1}`,
      floor: '2',
    }));
    const progress = () => store.selectSignal(selectBulkProgress)();
    const nextSave = () => http.expectOne({ method: 'POST', url: ZONES });

    beforeEach(() => {
      openPage();
      store.dispatch(ControllersPageActions.bulkAssignSubmitted({ drafts }));
    });

    it('saves one after the other and goes on after a failure in the middle', () => {
      const first = nextSave();
      expect(first.request.body.name).toBe('Room 1');
      first.flush({ id: 1, name: 'Room 1', floor: '2' });
      expect(progress()).toMatchObject({ saved: 1, running: true });

      const second = nextSave();
      expect(second.request.body.name).toBe('Room 2');
      second.flush({ detail: 'Zone Lab uses it.' }, problem(409));

      const third = nextSave();
      expect(third.request.body.name).toBe('Room 3');
      third.flush({ id: 3, name: 'Room 3', floor: '2' });

      expect(progress()).toMatchObject({ total: 3, saved: 2, running: false });
      expect(progress()?.failed.map(({ controller, message }) => [controller.name, message])).toEqual([
        ['VAV-2', 'Someone else assigned this controller. Zone Lab uses it.'],
      ]);
      expect(rows().map(({ zoneName }) => zoneName)).toEqual(['Room 1', null, 'Room 3']);
    });

    it('sends only the failed controller again', () => {
      nextSave().flush({ id: 1, name: 'Room 1', floor: '2' });
      nextSave().flush({ detail: 'Try later.' }, problem(503));
      nextSave().flush({ id: 3, name: 'Room 3', floor: '2' });

      store.dispatch(ControllersPageActions.bulkRetryClicked());
      const retry = nextSave();
      expect(retry.request.body.name).toBe('Room 2');
      retry.flush({ id: 2, name: 'Room 2', floor: '2' });

      expect(progress()).toMatchObject({ saved: 3, failed: [], running: false });
    });

    it('stops when the session ends', () => {
      nextSave().flush({ id: 1, name: 'Room 1', floor: '2' });
      const second = nextSave();

      store.dispatch(SessionActions.signedOut({ expired: true }));
      store.dispatch(ControllersPageActions.closed());

      expect(second.cancelled).toBe(true);
      http.expectNone(ZONES);
    });
  });
});
