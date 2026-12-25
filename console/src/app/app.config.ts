import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideEffects } from '@ngrx/effects';
import { provideState, provideStore } from '@ngrx/store';
import * as controllersEffects from './controllers/controllers.effects';
import { controllersFeature } from './controllers/controllers.reducer';
import * as gatewaysEffects from './gateways/gateways.effects';
import { gatewaysFeature } from './gateways/gateways.reducer';
import { authInterceptor } from './session/auth-interceptor';
import { restoreSession } from './session/restore-session';
import * as sessionEffects from './session/session.effects';
import { sessionFeature } from './session/session.reducer';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors([authInterceptor])),
    provideStore(),
    provideState(sessionFeature),
    provideState(gatewaysFeature),
    provideState(controllersFeature),
    provideEffects(sessionEffects, gatewaysEffects, controllersEffects),
    provideAppInitializer(restoreSession),
  ],
};
