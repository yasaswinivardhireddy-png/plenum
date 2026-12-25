import './Loading.scss';

export function Loading({ text }: { text: string }) {
  return (
    <p className="loading" role="status">
      <span className="spinner-border spinner-border-sm" aria-hidden="true" />
      {text}
    </p>
  );
}
