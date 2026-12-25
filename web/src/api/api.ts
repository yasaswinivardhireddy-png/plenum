import type { SerializedError } from '@reduxjs/toolkit';
import {
  createApi,
  fetchBaseQuery,
  type BaseQueryFn,
  type FetchArgs,
  type FetchBaseQueryError,
} from '@reduxjs/toolkit/query/react';
import type { AppThunk, RootState } from '../app/store';
import { selectUser, signedIn, signedOut, type SessionInfo } from '../session/sessionSlice';
import { readToken, saveSession } from '../session/sessionStore';
import { mergeAlarm, mergeZones, type AlarmFilter } from './merge';
import type { Alarm, AlarmPage, Point, Session, SetpointResult, Site, Zone } from './types';

export type RequestError = FetchBaseQueryError | SerializedError;

export interface SetpointChange {
  zoneId: number;
  coolSetpoint: number;
  heatSetpoint: number;
  reason: string;
  /** One per action of the user. A retry sends the same key, so the server never carries out a change twice. */
  idempotencyKey: string;
}

const HOUR = 3_600_000;
const CHART_POINTS = 240;
const ALARMS_PER_PAGE = 25;

// Every mutation hook has an `error`, and the component with the button shows it.
const leaveErrorToComponent = () => {};

const sendRequest = fetchBaseQuery({
  baseUrl: `${window.location.origin}/api/v1`,
  timeout: 30_000,
  prepareHeaders: (headers) => {
    const token = readToken();
    if (token) headers.set('Authorization', `Bearer ${token}`);
  },
});

const sendWithSession: BaseQueryFn<string | FetchArgs, unknown, FetchBaseQueryError> = async (args, api, options) => {
  const token = readToken();
  const result = await sendRequest(args, api, options);
  // A late answer to an old token must not end the session that has replaced it.
  if (result.error?.status === 401 && token && token === readToken()) {
    api.dispatch(signedOut('expired'));
  }
  return result;
};

export const api = createApi({
  baseQuery: sendWithSession,
  tagTypes: ['Site', 'Zone', 'Alarm'],
  endpoints: (build) => ({
    signIn: build.mutation<SessionInfo, { email: string; password: string }>({
      // Not a plain `query`: its result would put the token into the Redux store.
      queryFn: async (credentials, { dispatch }, _options, send) => {
        const { data, error } = await send({ url: 'auth/token', method: 'POST', body: credentials });
        if (error) return { error };
        const session = data as Session;
        saveSession(session);
        const info = { user: session.user, expiresAt: session.expiresAt };
        dispatch(signedIn(info));
        return { data: info };
      },
    }),

    getSites: build.query<Site[], void>({
      query: () => 'sites',
      providesTags: ['Site'],
    }),

    getZones: build.query<Zone[], void>({
      query: () => 'zones',
      providesTags: ['Zone'],
    }),

    getZone: build.query<Zone, number>({
      query: (id) => `zones/${id}`,
      providesTags: ['Zone'],
    }),

    getTelemetry: build.query<Point[], { zoneId: number; hours: number }>({
      query: ({ zoneId, hours }) => {
        const now = Date.now();
        return {
          url: `zones/${zoneId}/telemetry`,
          params: {
            from: new Date(now - hours * HOUR).toISOString(),
            to: new Date(now).toISOString(),
            points: CHART_POINTS,
          },
        };
      },
    }),

    changeSetpoint: build.mutation<SetpointResult, SetpointChange>({
      query: ({ zoneId, idempotencyKey, ...body }) => ({
        url: `zones/${zoneId}/setpoint`,
        method: 'PUT',
        headers: { 'Idempotency-Key': idempotencyKey },
        body,
      }),
      onQueryStarted: ({ zoneId }, { dispatch, queryFulfilled }) => {
        queryFulfilled.then(({ data }) => dispatch(setpointConfirmed(zoneId, data)), leaveErrorToComponent);
      },
    }),

    getAlarms: build.infiniteQuery<AlarmPage, AlarmFilter, string | null>({
      infiniteQueryOptions: {
        initialPageParam: null,
        getNextPageParam: (lastPage) => lastPage.next,
      },
      query: ({ queryArg, pageParam }) => ({
        url: 'alarms',
        params: { ...queryArg, cursor: pageParam ?? undefined, limit: ALARMS_PER_PAGE },
      }),
      providesTags: ['Alarm'],
    }),

    acknowledgeAlarm: build.mutation<Alarm, number>({
      query: (id) => ({ url: `alarms/${id}/acknowledge`, method: 'POST' }),
      onQueryStarted: (id, lifecycle) => {
        const { dispatch, queryFulfilled } = lifecycle;
        const acknowledgedBy = selectUser(lifecycle.getState() as RootState)?.name ?? null;
        const acknowledgedAt = new Date().toISOString();
        dispatch(updateAlarm(id, (alarm) => Object.assign(alarm, { acknowledgedBy, acknowledgedAt })));

        queryFulfilled.then(
          ({ data }) => dispatch(alarmChanged(data)),
          () =>
            // Take back only our own change: the hub may have replaced the alarm in the meantime.
            dispatch(
              updateAlarm(id, (alarm) => {
                if (alarm.acknowledgedAt === acknowledgedAt) {
                  Object.assign(alarm, { acknowledgedBy: null, acknowledgedAt: null });
                }
              }),
            ),
        );
      },
    }),

    createWorkOrder: build.mutation<Alarm, number>({
      query: (id) => ({ url: `alarms/${id}/work-order`, method: 'POST' }),
      onQueryStarted: (_arg, { dispatch, queryFulfilled }) => {
        queryFulfilled.then(({ data }) => dispatch(alarmChanged(data)), leaveErrorToComponent);
      },
    }),

    decideProposal: build.mutation<Alarm, { id: number; decision: 'approve' | 'reject' }>({
      query: ({ id, decision }) => ({ url: `proposals/${id}/${decision}`, method: 'POST' }),
      onQueryStarted: (_arg, { dispatch, queryFulfilled }) => {
        queryFulfilled.then(({ data }) => dispatch(alarmChanged(data)), leaveErrorToComponent);
      },
    }),
  }),
});

export const {
  useSignInMutation,
  useGetSitesQuery,
  useGetZonesQuery,
  useGetZoneQuery,
  useGetTelemetryQuery,
  useChangeSetpointMutation,
  useGetAlarmsInfiniteQuery,
  useAcknowledgeAlarmMutation,
  useCreateWorkOrderMutation,
  useDecideProposalMutation,
} = api;

/** Loads everything that is on the screen again. */
export const refetchAll = () => api.util.invalidateTags(['Site', 'Zone', 'Alarm']);

/**
 * Changes cached data now. If the same data is being loaded at this moment, the answer can be older than the change and
 * would overwrite it, so the change is made once more after the answer.
 */
function changeCache(change: () => unknown, runningRequest?: Promise<unknown>) {
  change();
  void runningRequest?.then(change);
}

export const zonesChanged =
  (changed: Zone[]): AppThunk =>
  (dispatch) => {
    changeCache(
      () => dispatch(api.util.updateQueryData('getZones', undefined, (zones) => mergeZones(zones, changed))),
      dispatch(api.util.getRunningQueryThunk('getZones', undefined)),
    );
    for (const zone of changed) {
      changeCache(
        () => dispatch(api.util.updateQueryData('getZone', zone.id, () => zone)),
        dispatch(api.util.getRunningQueryThunk('getZone', zone.id)),
      );
    }
  };

/** Makes the same change in every alarm list that is in the cache. */
const alarmListsChanged =
  (change: (pages: AlarmPage[], filter: AlarmFilter) => void): AppThunk =>
  (dispatch, getState) => {
    for (const filter of api.util.selectCachedArgsForQuery(getState(), 'getAlarms')) {
      changeCache(
        () => dispatch(api.util.updateQueryData('getAlarms', filter, ({ pages }) => change(pages, filter))),
        dispatch(api.util.getRunningQueryThunk('getAlarms', filter)),
      );
    }
  };

export const alarmChanged =
  (alarm: Alarm): AppThunk =>
  (dispatch) => {
    dispatch(alarmListsChanged((pages, filter) => mergeAlarm(pages, alarm, filter)));
    dispatch(api.util.invalidateTags(['Site'])); // The sites carry the number of open alarms.
  };

const updateAlarm = (id: number, change: (alarm: Alarm) => void) =>
  alarmListsChanged((pages) => {
    const alarm = pages.flatMap((page) => page.items).find((item) => item.id === id);
    if (alarm) change(alarm);
  });

/** Shows the new setpoints at once instead of with the next reading. */
const setpointConfirmed =
  (zoneId: number, { coolSetpoint, heatSetpoint }: SetpointResult): AppThunk =>
  (dispatch) => {
    const change = (zone?: Zone) => {
      if (zone?.latest) Object.assign(zone.latest, { coolSetpoint, heatSetpoint });
    };
    dispatch(api.util.updateQueryData('getZone', zoneId, change));
    dispatch(
      api.util.updateQueryData('getZones', undefined, (zones) => change(zones.find((zone) => zone.id === zoneId))),
    );
  };
