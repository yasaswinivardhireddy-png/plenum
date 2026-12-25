import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Action, Store, provideState, provideStore } from '@ngrx/store';
import { controllersFeature } from '../controllers/controllers.reducer';
import { gatewaysFeature } from '../gateways/gateways.reducer';
import { sessionFeature } from '../session/session.reducer';

/**
 * Shows a component with the real store and offers what a user can do with it: read texts, press buttons and fill in
 * fields. Fields are found by their label and buttons by their text.
 */
export async function render<T>(
  component: Type<T>,
  { inputs = {}, actions = [] }: { inputs?: Record<string, unknown>; actions?: Action[] } = {},
) {
  TestBed.configureTestingModule({
    providers: [
      provideStore(),
      provideState(sessionFeature),
      provideState(gatewaysFeature),
      provideState(controllersFeature),
    ],
  });
  const store = TestBed.inject(Store);
  actions.forEach((action) => store.dispatch(action));
  const dispatch = vi.spyOn(store, 'dispatch');

  const fixture = TestBed.createComponent(component);
  Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
  await fixture.whenStable();
  const root: HTMLElement = fixture.nativeElement;

  const textOf = (element: Element) => (element.textContent ?? '').replace(/\s+/g, ' ').trim();
  const findButton = (text: string) =>
    [...root.querySelectorAll('button')].find((button) => textOf(button).startsWith(text));

  function button(text: string): HTMLButtonElement {
    const found = findButton(text);
    if (!found) throw new Error(`There is no button "${text}".`);
    return found;
  }

  function field(label: string): HTMLInputElement {
    const found = [...root.querySelectorAll('label')].find((element) => textOf(element).startsWith(label));
    if (!found?.control) throw new Error(`There is no field "${label}".`);
    return found.control as HTMLInputElement;
  }

  return {
    root,
    store,
    dispatch,
    fixture,
    button,
    field,
    text: () => textOf(root),
    hasButton: (text: string) => findButton(text) !== undefined,
    async click(text: string) {
      button(text).click();
      await fixture.whenStable();
    },
    async type(label: string, value: string) {
      const input = field(label);
      input.value = value;
      input.dispatchEvent(new Event('input'));
      input.dispatchEvent(new Event('blur'));
      await fixture.whenStable();
    },
  };
}
