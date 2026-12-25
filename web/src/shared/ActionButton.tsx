import { useLayoutEffect, useRef, type ButtonHTMLAttributes } from 'react';

interface Props extends ButtonHTMLAttributes<HTMLButtonElement> {
  /** The text while the request is running, for example "Approving…". The button cannot be pressed again meanwhile. */
  busyText?: string | false;
}

/** A button that starts a request and does not lose the keyboard focus. */
export function ActionButton({ busyText, onClick, children, ...rest }: Props) {
  const ref = useRef<HTMLButtonElement>(null);

  // The button often disappears when its work is done. The focus then moves to the block that contained it.
  useLayoutEffect(() => {
    const button = ref.current;
    return () => {
      if (document.activeElement === button) button?.closest<HTMLElement>('[tabindex="-1"]')?.focus();
    };
  }, []);

  // aria-disabled instead of disabled: a disabled button would drop the focus.
  return (
    <button ref={ref} type="button" aria-disabled={Boolean(busyText)} onClick={busyText ? undefined : onClick} {...rest}>
      {busyText || children}
    </button>
  );
}
