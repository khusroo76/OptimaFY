import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { OfflineBanner } from '@/components/OfflineBanner';

/**
 * FR-15: the banner follows `navigator.onLine` and the window's `online` / `offline` events.
 * jsdom reports `onLine === true` and never fires the events, so the flag is stubbed per test.
 */

let online = true;

function setOnline(value: boolean, event?: 'online' | 'offline') {
  act(() => {
    online = value;
    if (event) fireEvent(window, new Event(event));
  });
}

describe('OfflineBanner', () => {
  afterEach(() => {
    Reflect.deleteProperty(window.navigator, 'onLine');
  });

  it('renders nothing while the browser reports a connection', () => {
    online = true;
    Object.defineProperty(window.navigator, 'onLine', { configurable: true, get: () => online });

    render(<OfflineBanner />);

    expect(screen.queryByText('You are offline. Screens will retry once the connection returns.')).toBeNull();
  });

  it('shows the offline copy when the browser starts disconnected and clears on reconnect', () => {
    online = false;
    Object.defineProperty(window.navigator, 'onLine', { configurable: true, get: () => online });

    render(<OfflineBanner />);

    expect(
      screen.getByText('You are offline. Screens will retry once the connection returns.'),
    ).toBeInTheDocument();

    setOnline(true, 'online');

    expect(screen.queryByText('You are offline. Screens will retry once the connection returns.')).toBeNull();
  });

  it('appears when the connection drops while the app is open', () => {
    online = true;
    Object.defineProperty(window.navigator, 'onLine', { configurable: true, get: () => online });

    render(<OfflineBanner />);
    expect(screen.queryByText('You are offline. Screens will retry once the connection returns.')).toBeNull();

    setOnline(false, 'offline');

    expect(
      screen.getByText('You are offline. Screens will retry once the connection returns.'),
    ).toBeInTheDocument();
  });
});
