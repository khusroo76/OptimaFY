import { useEffect, useState } from 'react';

/**
 * `navigator.onLine` as React state, kept current with the window `online` / `offline` events
 * (FR-15). The browser's flag is a hint only — a request that still fails shows its own error and
 * retry; the banner just tells the operator why the retries are failing.
 */
export function useOnline(): boolean {
  const [online, setOnline] = useState(() => (typeof navigator === 'undefined' ? true : navigator.onLine));

  useEffect(() => {
    const goOnline = () => setOnline(true);
    const goOffline = () => setOnline(false);

    window.addEventListener('online', goOnline);
    window.addEventListener('offline', goOffline);

    return () => {
      window.removeEventListener('online', goOnline);
      window.removeEventListener('offline', goOffline);
    };
  }, []);

  return online;
}
