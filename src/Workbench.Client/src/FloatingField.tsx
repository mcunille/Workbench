import type { ReactNode } from 'react';

export function FloatingField({ label, htmlFor, children, compact = false }: {
  label: string;
  htmlFor: string;
  children: ReactNode;
  compact?: boolean;
}) {
  return (
    <div className={`floating-field${compact ? ' floating-field-compact' : ''}`}>
      {children}
      <label className="field-label" htmlFor={htmlFor}>{label}</label>
    </div>
  );
}
