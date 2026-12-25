import { render } from '../testing/render';
import { SessionActions } from './session.actions';
import { SignIn } from './sign-in';

describe('SignIn', () => {
  it('asks for both values, goes to the first empty field and sends nothing', async () => {
    const page = await render(SignIn);
    await page.click('Sign in');

    expect(page.text().match(/Fill in this field\./g)).toHaveLength(2);
    expect(page.field('Email').getAttribute('aria-invalid')).toBe('true');
    expect(document.activeElement).toBe(page.field('Email'));
    expect(page.dispatch).not.toHaveBeenCalled();
  });

  it('explains what an email address looks like', async () => {
    const page = await render(SignIn);
    await page.type('Email', 'admin');

    expect(page.text()).toContain('Enter an email address, for example name@company.com.');
  });

  it('sends the email and the password', async () => {
    const page = await render(SignIn);
    await page.type('Email', 'admin@meridian.example');
    await page.type('Password', 'secret');
    await page.click('Sign in');

    expect(page.dispatch).toHaveBeenCalledExactlyOnceWith(
      SessionActions.signInSubmitted({ email: 'admin@meridian.example', password: 'secret' }),
    );
  });

  it('says that the session has ended', async () => {
    const page = await render(SignIn, { actions: [SessionActions.signedOut({ expired: true })] });

    expect(page.root.querySelector('[role="alert"]')?.textContent).toContain('Your session has ended.');
  });

  it('shows why the sign-in failed', async () => {
    const page = await render(SignIn, { actions: [SessionActions.signInFailed({ message: 'Too many attempts.' })] });

    expect(page.root.querySelector('[role="alert"]')?.textContent).toContain('Too many attempts.');
  });
});
