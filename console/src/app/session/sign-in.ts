import { Component, inject } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Store } from '@ngrx/store';
import { checkForm, fieldError, filled } from '../shared/form-errors';
import { SessionActions } from './session.actions';
import { sessionFeature } from './session.reducer';

@Component({
  selector: 'app-sign-in',
  imports: [ReactiveFormsModule],
  templateUrl: './sign-in.html',
})
export class SignIn {
  private readonly store = inject(Store);

  protected readonly signingIn = this.store.selectSignal(sessionFeature.selectSigningIn);
  protected readonly expired = this.store.selectSignal(sessionFeature.selectExpired);
  protected readonly error = this.store.selectSignal(sessionFeature.selectError);
  protected readonly fieldError = fieldError;

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [filled, Validators.email]],
    password: ['', Validators.required],
  });

  protected signIn(element: HTMLFormElement) {
    if (checkForm(this.form, element)) {
      this.store.dispatch(SessionActions.signInSubmitted(this.form.getRawValue()));
    }
  }
}
