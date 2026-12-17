import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ColumnsType } from 'antd/es/table';
import { describe, expect, it, vi } from 'vitest';
import { DataTable } from '@/components/DataTable';

/**
 * FR-13: one grid for every screen — rows, a shared empty state, an inline error with retry and a
 * column-visibility menu that never lets the last column be hidden. Paging stays server-side.
 */

interface Row {
  id: string;
  ref: string;
  name: string;
  state: string;
}

const ROWS: Row[] = [
  { id: 'r-1', ref: 'CL-001', name: 'Al Noor Trading', state: 'Active' },
  { id: 'r-2', ref: 'CL-002', name: 'Gulf Star', state: 'Inactive' },
];

const COLUMNS: ColumnsType<Row> = [
  { title: 'Ref', dataIndex: 'ref', key: 'ref' },
  { title: 'Name', dataIndex: 'name', key: 'name' },
  { title: 'State', dataIndex: 'state', key: 'state' },
];

async function toggleColumn(label: string) {
  if (!screen.queryByRole('menu')) {
    fireEvent.click(screen.getByRole('button', { name: 'Columns' }));
  }
  const menu = await screen.findByRole('menu');
  fireEvent.click(within(menu).getByText(label));
}

describe('DataTable', () => {
  it('renders the rows it is given', () => {
    render(<DataTable<Row> columns={COLUMNS} dataSource={ROWS} rowKey="id" />);

    expect(screen.getByText('CL-001')).toBeInTheDocument();
    expect(screen.getByText('Gulf Star')).toBeInTheDocument();
  });

  it('shows the shared empty state with the caller copy when there are no rows', () => {
    render(<DataTable<Row> columns={COLUMNS} dataSource={[]} rowKey="id" emptyText="No clients yet" />);

    expect(screen.getByText('No clients yet')).toBeInTheDocument();
  });

  it('replaces the table with the error state and calls retry', () => {
    const onRetry = vi.fn();
    render(
      <DataTable<Row>
        columns={COLUMNS}
        dataSource={[]}
        rowKey="id"
        error="The server is unavailable."
        onRetry={onRetry}
      />,
    );

    expect(screen.getByText('The server is unavailable.')).toBeInTheDocument();
    expect(screen.queryByRole('table')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });

  it('hides a column through the visibility menu', async () => {
    render(<DataTable<Row> columns={COLUMNS} dataSource={ROWS} rowKey="id" />);

    expect(screen.getByRole('columnheader', { name: 'State' })).toBeInTheDocument();

    await toggleColumn('State');

    await waitFor(() => expect(screen.queryByRole('columnheader', { name: 'State' })).toBeNull());
    expect(screen.getByRole('columnheader', { name: 'Ref' })).toBeInTheDocument();
  });

  it('refuses to hide the last visible column', async () => {
    render(<DataTable<Row> columns={COLUMNS} dataSource={ROWS} rowKey="id" />);

    await toggleColumn('Ref');
    await waitFor(() => expect(screen.queryByRole('columnheader', { name: 'Ref' })).toBeNull());
    await toggleColumn('State');
    await waitFor(() => expect(screen.queryByRole('columnheader', { name: 'State' })).toBeNull());

    await toggleColumn('Name');

    expect(screen.getByRole('columnheader', { name: 'Name' })).toBeInTheDocument();
  });

  it('offers no visibility menu for a two-column table', () => {
    render(<DataTable<Row> columns={COLUMNS.slice(0, 2)} dataSource={ROWS} rowKey="id" />);

    expect(screen.queryByRole('button', { name: 'Columns' })).toBeNull();
  });

  it('passes server-side paging through without slicing the rows itself', async () => {
    const onChange = vi.fn();
    render(
      <DataTable<Row>
        columns={COLUMNS}
        dataSource={ROWS}
        rowKey="id"
        pagination={{ current: 1, pageSize: 2, total: 5 }}
        onChange={onChange}
      />,
    );

    expect(screen.getByText('CL-001')).toBeInTheDocument();
    expect(screen.getByText('Gulf Star')).toBeInTheDocument();

    fireEvent.click(screen.getByTitle('2'));

    await waitFor(() => expect(onChange).toHaveBeenCalled());
    expect(onChange.mock.calls[0]?.[0]).toMatchObject({ current: 2, pageSize: 2 });
  });
});
