import { Typography } from 'antd';
import type { ReactNode } from 'react';

interface PageHeaderProps {
  title: ReactNode;
  subtitle?: ReactNode;
  /** Small print under the subtitle: scope hints, gap notes, sample badges. */
  note?: ReactNode;
  /** Right-aligned actions (buttons, links). */
  extra?: ReactNode;
}

/** The screen heading every page opens with (FR-13): title, subtitle, optional note and actions. */
export function PageHeader({ title, subtitle, note, extra }: PageHeaderProps) {
  return (
    <header className="of-page-header">
      <div className="of-page-header__text">
        <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
          {title}
        </Typography.Title>
        {subtitle ? (
          <Typography.Paragraph type="secondary" style={{ marginBottom: 4 }}>
            {subtitle}
          </Typography.Paragraph>
        ) : null}
        {note ? (
          <Typography.Paragraph type="secondary" style={{ fontSize: 12, marginBottom: 0 }}>
            {note}
          </Typography.Paragraph>
        ) : null}
      </div>
      {extra ? <div className="of-page-header__extra">{extra}</div> : null}
    </header>
  );
}
