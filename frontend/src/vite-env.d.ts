/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_APP_NAME?: string;
  readonly VITE_DATA_MODE?: 'live' | 'mixed' | 'mock';
  readonly VITE_DEV_OTP_STEP?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
