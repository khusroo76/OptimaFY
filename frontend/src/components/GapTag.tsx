import { Tag, Tooltip } from 'antd';

/**
 * Names a backend gap behind a value that IS live but only partly scoped (for example an
 * organisation-wide counter where the per-KAM slice needs gap B3). The Sample chip (`MockBadge`)
 * is for values that are placeholders; this chip never claims the number is sample data.
 */
export function GapTag({ gap }: { gap: string }) {
  return (
    <Tooltip title={`Backend gap ${gap}`}>
      <Tag style={{ marginInlineEnd: 0 }}>{gap}</Tag>
    </Tooltip>
  );
}
