export type DataMode = 'live' | 'mixed' | 'mock';

function readDataMode(): DataMode {
  const raw = import.meta.env.VITE_DATA_MODE;
  return raw === 'live' || raw === 'mock' ? raw : 'mixed';
}

/**
 * Build-time settings. Nothing secret lives here: tokens are storage, never configuration.
 */
export const env = {
  appName: import.meta.env.VITE_APP_NAME ?? 'OptimaFY',
  dataMode: readDataMode(),
  /** Opt-in second sign-in step: sends `isDev: 1` and expects the host to answer with a challenge. */
  devOtpStep: import.meta.env.VITE_DEV_OTP_STEP === 'true',
} as const;
