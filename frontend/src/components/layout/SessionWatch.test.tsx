import { act, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SessionWatch } from '@/components/layout/SessionWatch';

/**
 * FR-14 idle guard: the warning appears after 25 idle minutes, "Stay signed in" restarts the
 * window, and 30 idle minutes sign the user out and return them to sign-in.
 */

const signOut = vi.fn();

vi.mock('@/app/AuthProvider', () => ({
  useAuth: () => ({ signOut }),
}));

function renderWatch() {
  return render(
    <MemoryRouter initialEntries={['/kam']}>
      <Routes>
        <Route
          path="/kam"
          element={
            <>
              <SessionWatch />
              <div>KAM screen</div>
            </>
          }
        />
        <Route path="/login" element={<div>Sign-in screen</div>} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('SessionWatch', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    signOut.mockReset();
    signOut.mockResolvedValue(undefined);
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('stays quiet while the user is active', () => {
    renderWatch();

    act(() => {
      vi.advanceTimersByTime(10 * 60_000);
    });

    expect(screen.queryByText('Still working?')).toBeNull();
    expect(signOut).not.toHaveBeenCalled();
  });

  it('warns after 25 idle minutes and lets the user stay signed in', () => {
    renderWatch();

    act(() => {
      vi.advanceTimersByTime(25 * 60_000);
    });

    expect(screen.getByText('Still working?')).toBeInTheDocument();

    act(() => {
      fireEvent.click(screen.getByRole('button', { name: 'Stay signed in' }));
    });

    expect(signOut).not.toHaveBeenCalled();

    // The window restarted at the click: 20 more idle minutes (45 since mount) would have expired
    // a session whose clock had not been reset, and must not expire this one.
    act(() => {
      vi.advanceTimersByTime(20 * 60_000);
    });

    expect(signOut).not.toHaveBeenCalled();
  });

  it('signs the user out after 30 idle minutes and returns to sign-in', async () => {
    renderWatch();

    await act(async () => {
      vi.advanceTimersByTime(30 * 60_000);
    });

    expect(signOut).toHaveBeenCalledTimes(1);
    expect(screen.getByText('Sign-in screen')).toBeInTheDocument();
  });
});
