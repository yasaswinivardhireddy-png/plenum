import { App } from './app';
import { Role } from './api/models';
import { ControllersPageActions } from './controllers/controllers.actions';
import { SessionActions } from './session/session.actions';
import { render } from './testing/render';
import { user } from './testing/test-data';

const signedInAs = (role: Role) => ({ actions: [SessionActions.restored({ user: user({ role }) })] });

describe('App', () => {
  it('shows the sign-in page first', async () => {
    const page = await render(App);

    expect(page.root.querySelector('h1')?.textContent).toBe('Sign in');
    expect(page.hasButton('Sign out')).toBe(false);
  });

  it.each<Role>(['Viewer', 'Operator', 'Agent'])(
    'tells a user with the role %s that it is not enough',
    async (role) => {
      const page = await render(App, signedInAs(role));

      expect(page.root.querySelector('h1')?.textContent).toBe('Only administrators can use this console');
      expect(page.text()).toContain(`Your role is ${role}.`);
      expect(page.dispatch).not.toHaveBeenCalledWith(ControllersPageActions.opened());
    },
  );

  it('opens the controllers page for an administrator and closes it on sign-out', async () => {
    const page = await render(App, signedInAs('Admin'));
    expect(page.root.querySelector('h1')?.textContent).toBe('Controllers');
    expect(page.dispatch).toHaveBeenCalledWith(ControllersPageActions.opened());

    await page.click('Sign out');
    expect(page.root.querySelector('h1')?.textContent).toBe('Sign in');
    expect(page.dispatch).toHaveBeenCalledWith(ControllersPageActions.closed());
  });
});
