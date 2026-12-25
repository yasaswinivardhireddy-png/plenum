import { createActionGroup, props } from '@ngrx/store';
import { User } from '../api/models';

export const SessionActions = createActionGroup({
  source: 'Session',
  events: {
    Restored: props<{ user: User }>(),
    'Sign In Submitted': props<{ email: string; password: string }>(),
    'Sign In Succeeded': props<{ user: User }>(),
    'Sign In Failed': props<{ message: string }>(),
    /** `expired` is true when the API no longer accepts the token, and false when the user signs out. */
    'Signed Out': props<{ expired: boolean }>(),
  },
});
