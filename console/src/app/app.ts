import { Component, inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { ControllersPage } from './controllers/controllers-page';
import { SessionActions } from './session/session.actions';
import { sessionFeature } from './session/session.reducer';
import { SignIn } from './session/sign-in';
import { KeepFocus } from './shared/keep-focus';

/** There is no router: the session alone decides which of the three pages is shown. */
@Component({
  selector: 'app-root',
  imports: [ControllersPage, SignIn],
  hostDirectives: [KeepFocus],
  templateUrl: './app.html',
})
export class App {
  private readonly store = inject(Store);

  protected readonly user = this.store.selectSignal(sessionFeature.selectUser);

  protected signOut() {
    this.store.dispatch(SessionActions.signedOut({ expired: false }));
  }
}
