import { Modal } from 'antd';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthProvider';
import { idleMinutesLeft, idlePhase, type IdlePhase } from '@/app/sessionTiming';

const ACTIVITY_EVENTS = ['pointerdown', 'keydown', 'wheel', 'touchstart'] as const;
/** How often the idle clock is read. Coarse on purpose: the window is minutes, not seconds. */
const TICK_MS = 15_000;

/**
 * FR-14 idle guard, mounted once inside the shell: a modal warns after 25 idle minutes and the
 * user is signed out at 30. Any pointer, key, wheel or touch activity restarts the window; "Stay
 * signed in" restarts it explicitly. The host still owns token expiry (AuthProvider refreshes
 * before `expiresAt`); this keeps a walked-away desk from staying signed in.
 */
export function SessionWatch() {
  const { t } = useTranslation();
  const { signOut } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const lastActivity = useRef(Date.now());
  const signingOut = useRef(false);
  const [phase, setPhase] = useState<IdlePhase>('active');
  const [minutesLeft, setMinutesLeft] = useState(0);

  const touch = useCallback(() => {
    lastActivity.current = Date.now();
  }, []);

  const endSession = useCallback(
    (returnTo: string | null) => {
      if (signingOut.current) return;
      signingOut.current = true;
      void signOut().finally(() => {
        // `from` makes the login screen say the session ended and return here after signing in.
        navigate('/login', { replace: true, state: returnTo ? { from: returnTo } : undefined });
      });
    },
    [navigate, signOut],
  );

  useEffect(() => {
    for (const event of ACTIVITY_EVENTS) window.addEventListener(event, touch, { passive: true });
    return () => {
      for (const event of ACTIVITY_EVENTS) window.removeEventListener(event, touch);
    };
  }, [touch]);

  const currentPath = location.pathname;

  useEffect(() => {
    const tick = () => {
      const now = Date.now();
      const next = idlePhase(lastActivity.current, now);
      setMinutesLeft(idleMinutesLeft(lastActivity.current, now));

      if (next === 'expired') {
        setPhase('active');
        endSession(currentPath);
        return;
      }
      setPhase(next);
    };

    const timer = window.setInterval(tick, TICK_MS);
    return () => window.clearInterval(timer);
  }, [currentPath, endSession]);

  const stay = () => {
    touch();
    setPhase('active');
  };

  return (
    <Modal
      open={phase === 'warning'}
      title={t('shell.idleTitle')}
      okText={t('shell.idleStay')}
      cancelText={t('common.signOut')}
      onOk={stay}
      onCancel={() => endSession(null)}
      closable={false}
      maskClosable={false}
      keyboard={false}
    >
      {t('shell.idleBody', { minutes: minutesLeft })}
    </Modal>
  );
}
