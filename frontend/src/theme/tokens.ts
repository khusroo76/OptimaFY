/**
 * OptimaFY design tokens (FR-02). The Ant Design theme and the raw CSS variables
 * (src/styles/tokens.css) both read from these values — one source of truth.
 */
export const palette = {
  primary: '#174A7E',
  primaryHover: '#1F5C99',
  primaryActive: '#123A64',
  primarySoft: '#E8EFF6',
  accent: '#159D9A',
  accentSoft: '#E3F4F3',
  layout: '#F5F7FA',
  surface: '#FFFFFF',
  border: '#DCE3EC',
  borderSoft: '#E9EEF4',
  ink: '#12263F',
  inkMuted: '#5A6B82',
  success: '#1F9D55',
  warning: '#C97C0A',
  danger: '#C0392B',
  info: '#174A7E',
  bandGreen: '#1F9D55',
  bandAmber: '#C97C0A',
  bandRed: '#C0392B',
  bandPurple: '#6B3FA0',
  bandBlack: '#12263F',
} as const;

export const fontSans =
  "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, 'Helvetica Neue', Arial, 'Noto Sans Arabic', sans-serif";

export const radius = { sm: 6, md: 8, lg: 12, pill: 999 } as const;

export const space = { xs: 4, sm: 8, md: 12, lg: 16, xl: 24, xxl: 32 } as const;

export const shadow = {
  card: '0 1px 2px rgba(18, 38, 63, 0.06), 0 4px 12px rgba(18, 38, 63, 0.06)',
} as const;
