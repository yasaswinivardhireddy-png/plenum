import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { KeepFocus } from './keep-focus';

@Component({
  selector: 'app-test-page',
  hostDirectives: [KeepFocus],
  template: `
    <h1 tabindex="-1" id="title">Page</h1>
    <ul>
      @for (row of rows(); track row) {
        <li>
          <button [id]="'rename-' + row">Rename</button>
          @if (assigned()) {
            <button [id]="'unassign-' + row">Unassign</button>
          }
        </li>
      }
    </ul>
  `,
})
class TestPage {
  readonly rows = signal([1, 2, 3]);
  readonly assigned = signal(true);
}

describe('KeepFocus', () => {
  /** Puts the focus on a button, changes the page and returns the id of the element that has the focus then. */
  async function focusAfter(focused: string, change: (page: TestPage) => void) {
    const fixture = TestBed.createComponent(TestPage);
    await fixture.whenStable();
    document.getElementById(focused)?.focus();

    change(fixture.componentInstance);
    await fixture.whenStable();
    return document.activeElement?.id;
  }

  it('moves to the other button of the row when the focused button disappears', async () => {
    expect(await focusAfter('unassign-2', (page) => page.assigned.set(false))).toBe('rename-2');
  });

  it('moves to the next row when the focused row disappears', async () => {
    expect(await focusAfter('rename-2', (page) => page.rows.set([1, 3]))).toBe('rename-3');
  });

  it('moves to the previous row when the focused row was the last one', async () => {
    expect(await focusAfter('rename-3', (page) => page.rows.set([1, 2]))).toBe('rename-2');
  });

  it('moves to the heading when no row is left', async () => {
    expect(await focusAfter('rename-2', (page) => page.rows.set([]))).toBe('title');
  });

  it('leaves the focus alone when something else disappears', async () => {
    expect(await focusAfter('rename-1', (page) => page.assigned.set(false))).toBe('rename-1');
  });
});
