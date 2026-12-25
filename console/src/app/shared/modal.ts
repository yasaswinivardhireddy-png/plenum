import { Directive, ElementRef, afterNextRender, inject } from '@angular/core';

/** Opens a native dialog as soon as it is on the page. */
@Directive({ selector: 'dialog[appModal]' })
export class Modal {
  constructor() {
    const dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
    afterNextRender(() => dialog.showModal());
  }
}
