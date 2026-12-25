interface Props<T> {
  label: string;
  options: readonly { value: T; text: string }[];
  value: T;
  onChange: (value: T) => void;
}

/** A row of buttons of which exactly one is pressed. */
export function Choice<T extends string | number>({ label, options, value, onChange }: Props<T>) {
  return (
    <div className="btn-group btn-group-sm" role="group" aria-label={label}>
      {options.map((option) => (
        <button
          key={option.value}
          type="button"
          className={`btn btn-outline-primary ${option.value === value ? 'active' : ''}`}
          aria-pressed={option.value === value}
          onClick={() => onChange(option.value)}
        >
          {option.text}
        </button>
      ))}
    </div>
  );
}
