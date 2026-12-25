import { Directive, ElementRef, afterEveryRender, inject } from '@angular/core';

// Without text fields, because a phone opens its keyboard for them.
const FOCUSABLE = 'button, input[type="checkbox"], [tabindex]';

/**
 * A button often disappears when it has done its work, for example "Unassign". The browser then drops the focus, and
 * keyboard and screen reader users lose their place. This directive moves the focus to what has taken the place of the
 * button, or to the nearest element around it.
 */
@Directive()
export class KeepFocus {
  constructor() {
    // The focused element and everything around it, from the inside to the outside, with the position in the parent.
    let path: { element: Element; position: number }[] = [];

    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    host.addEventListener('focusin', (event) => {
      path = [];
      for (let element = event.target as Element | null; element; element = element.parentElement) {
        path.push({ element, position: Array.from(element.parentElement?.children ?? []).indexOf(element) });
      }
    });

    afterEveryRender(() => {
      if (path.length === 0 || path[0].element.isConnected) return;

      const level = path.findIndex(({ element }) => element.isConnected && element.querySelector(FOCUSABLE));
      if (level > 0) {
        const around = path[level].element;
        const successor = around.children[path[level - 1].position] ?? around.lastElementChild;
        (findFocusable(successor) ?? findFocusable(around))?.focus({ preventScroll: true });
      }
      path = [];
    });
  }
}

function findFocusable(element: Element): HTMLElement | null {
  return element.matches(FOCUSABLE) ? (element as HTMLElement) : element.querySelector<HTMLElement>(FOCUSABLE);
}
