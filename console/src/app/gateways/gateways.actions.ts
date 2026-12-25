import { createActionGroup, props } from '@ngrx/store';
import { Gateway } from '../api/models';

export const GatewaysApiActions = createActionGroup({
  source: 'Gateways API',
  events: {
    'Load Succeeded': props<{ gateways: Gateway[] }>(),
    'Load Failed': props<{ message: string }>(),
  },
});
