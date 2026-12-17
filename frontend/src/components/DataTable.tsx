import type { TableProps } from 'antd';
import { Button, Dropdown, Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Columns3 } from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { EmptyState } from '@/components/EmptyState';
import { ErrorState } from '@/components/ErrorState';

interface DataTableProps<T extends object> {
  columns: ColumnsType<T>;
  dataSource?: T[];
  rowKey: keyof T & string;
  loading?: boolean;
  /** Failure copy; when set the table is replaced by `ErrorState` (per-widget isolation, FR-15). */
  error?: string;
  onRetry?: () => void;
  emptyText?: ReactNode;
  /** `false` (default) means the endpoint's page is the whole table; paging stays server-side. */
  pagination?: TableProps<T>['pagination'];
  scroll?: TableProps<T>['scroll'];
  size?: TableProps<T>['size'];
  /** Server-side page / sort callback; the wire decides both, never the browser. */
  onChange?: TableProps<T>['onChange'];
  /** Column-visibility menu (default: on when there are more than two columns). */
  columnVisibility?: boolean;
}

function entryKey<T>(column: ColumnsType<T>[number], index: number): string {
  const record = column as { key?: unknown; dataIndex?: unknown };
  if (record.key !== undefined && record.key !== null) return String(record.key);
  if (typeof record.dataIndex === 'string' || typeof record.dataIndex === 'number') {
    return String(record.dataIndex);
  }
  return `column-${index}`;
}

function entryLabel<T>(column: ColumnsType<T>[number], fallback: string): string {
  return typeof column.title === 'string' ? column.title : fallback;
}

/**
 * The one grid (FR-13): loading, empty, error + retry and a column-visibility menu over AntD's
 * `Table`. Paging and sorting are controlled by the caller — the endpoint's page is the truth, so
 * the table never slices or sorts rows the server already decided.
 */
export function DataTable<T extends object>({
  columns,
  dataSource,
  rowKey,
  loading = false,
  error,
  onRetry,
  emptyText,
  pagination = false,
  scroll,
  size = 'small',
  onChange,
  columnVisibility,
}: DataTableProps<T>) {
  const { t } = useTranslation();
  const [hidden, setHidden] = useState<ReadonlySet<string>>(() => new Set<string>());

  const keyed = useMemo(
    () => columns.map((column, index) => ({ key: entryKey(column, index), column })),
    [columns],
  );
  const visibleKeys = keyed.filter((entry) => !hidden.has(entry.key)).map((entry) => entry.key);
  const visibleColumns = keyed.filter((entry) => !hidden.has(entry.key)).map((entry) => entry.column);
  const showVisibility = columnVisibility ?? columns.length > 2;

  const toggle = (key: string) => {
    setHidden((current) => {
      const next = new Set(current);
      if (next.has(key)) {
        next.delete(key);
        return next;
      }
      // Never let the menu hide the last remaining column.
      if (keyed.every((entry) => entry.key === key || next.has(entry.key))) return current;
      next.add(key);
      return next;
    });
  };

  if (error) return <ErrorState message={error} onRetry={onRetry} />;

  return (
    <div className="of-table">
      {showVisibility ? (
        <div className="of-table__toolbar">
          <Dropdown
            trigger={['click']}
            menu={{
              selectable: true,
              multiple: true,
              selectedKeys: visibleKeys,
              items: keyed.map((entry) => ({
                key: entry.key,
                label: entryLabel(entry.column, entry.key),
              })),
              onClick: ({ key }) => toggle(key),
            }}
          >
            <Button type="text" size="small" icon={<Columns3 size={16} aria-hidden />}>
              {t('common.columns')}
            </Button>
          </Dropdown>
        </div>
      ) : null}
      <Table<T>
        rowKey={rowKey}
        size={size}
        loading={loading}
        columns={visibleColumns}
        dataSource={dataSource ?? []}
        pagination={pagination}
        scroll={scroll}
        onChange={onChange}
        locale={{ emptyText: <EmptyState description={emptyText} /> }}
      />
    </div>
  );
}
