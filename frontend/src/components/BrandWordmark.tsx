import type { CSSProperties } from 'react';

/** Typographic OptimaFY wordmark — the product has no logo image (docs/wiki/17-Frontend-Roadmap.md). */
export function BrandWordmark({ size = 24, style }: { size?: number; style?: CSSProperties }) {
  return (
    <span className="of-wordmark" style={{ fontSize: size, ...style }}>
      Optima<span className="of-wordmark__accent">FY</span>
    </span>
  );
}
