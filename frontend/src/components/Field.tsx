import type { ReactNode } from 'react';

interface FieldProps {
  label: string;
  htmlFor: string;
  error?: string;
  hint?: string;
  children: ReactNode;
}

/** Label + control + one error/hint line; the form control is passed in so RHF stays in charge. */
export function Field({ label, htmlFor, error, hint, children }: FieldProps) {
  return (
    <div className="of-field">
      <label className="of-field__label" htmlFor={htmlFor}>
        {label}
      </label>
      {children}
      {error ? (
        <span className="of-field__error" role="alert">
          {error}
        </span>
      ) : hint ? (
        <span className="of-field__hint">{hint}</span>
      ) : null}
    </div>
  );
}
