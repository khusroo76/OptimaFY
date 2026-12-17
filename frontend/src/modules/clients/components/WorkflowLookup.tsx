import { Button, Card, Col, Input, Row, Segmented, Skeleton, Space, Typography } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCan } from '@/app/permissions';
import { EmptyState } from '@/components/EmptyState';
import { ErrorState } from '@/components/ErrorState';
import { StatusTag } from '@/components/StatusTag';
import { queryErrorText } from '@/components/queryHelpers';
import { useWorkflowDefinitions } from '@/modules/clients/hooks';

/** What a lookup card hands the caller when it is chosen. */
export interface WorkflowChoice {
  definitionId: string;
  version: number;
  workflowName: string;
}

interface WorkflowLookupProps {
  /** The workflow already bound / chosen, highlighted in the grid. */
  selected?: WorkflowChoice | null;
  onSelect: (choice: WorkflowChoice) => void;
  /** Wizard step and card embeds drop the heading (the parent supplies one). */
  compact?: boolean;
}

type StatusFilter = 'all' | 'published' | 'retired';

/**
 * FR-CL-12 — the workflow lookup: the published designs of the global catalogue as a card grid,
 * with a search box and an All / Published / Retired filter. Reads need `workflows.read`; choosing a
 * design for a client is `clients.caseflow`, so a reader without the bind code sees the cards but
 * not the button.
 */
export function WorkflowLookup({ selected, onSelect, compact = false }: WorkflowLookupProps) {
  const { t } = useTranslation();
  const canRead = useCan('workflows.read');
  const canBind = useCan('clients.caseflow');
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<StatusFilter>('all');

  const status = filter === 'all' ? undefined : filter === 'published' ? 'Published' : 'Retired';
  const list = useWorkflowDefinitions({ search: search.trim() || undefined, status });
  const loading = canRead && list.isPending;

  const cards = canRead && list.isError ? null : (list.data?.items ?? []);

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      {compact ? null : (
        <div>
          <Typography.Title level={5} style={{ marginBottom: 0 }}>
            {t('clients.workflow.lookupTitle')}
          </Typography.Title>
          <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
            {t('clients.workflow.lookupSubtitle')}
          </Typography.Paragraph>
        </div>
      )}

      <Space wrap size="small">
        <Input.Search
          allowClear
          value={search}
          onChange={(event) => setSearch(event.target.value)}
          placeholder={t('clients.workflow.searchPlaceholder')}
          aria-label={t('clients.workflow.searchLabel')}
          style={{ width: 280 }}
        />
        <Segmented<StatusFilter>
          value={filter}
          onChange={setFilter}
          options={[
            { value: 'all', label: t('clients.workflow.filterAll') },
            { value: 'published', label: t('clients.workflow.filterPublished') },
            { value: 'retired', label: t('clients.workflow.filterRetired') },
          ]}
        />
      </Space>

      {!canRead ? (
        <EmptyState description={t('common.notAvailableForRole')} />
      ) : list.isError ? (
        <ErrorState message={queryErrorText(list.error, t)} onRetry={() => void list.refetch()} />
      ) : loading ? (
        <Row gutter={[16, 16]}>
          {[0, 1, 2].map((key) => (
            <Col key={key} xs={24} md={12} xl={8}>
              <Card size="small">
                <Skeleton active paragraph={{ rows: 2 }} />
              </Card>
            </Col>
          ))}
        </Row>
      ) : cards && cards.length > 0 ? (
        <Row gutter={[16, 16]}>
          {cards.map((item) => {
            const isSelected =
              selected?.definitionId === item.definitionId && selected.version === item.currentVersion;
            const hasVersion = item.currentVersion > 0;

            return (
              <Col key={item.definitionId} xs={24} md={12} xl={8}>
                <Card
                  size="small"
                  title={item.workflowName}
                  extra={<StatusTag kind="configuration" value={item.status} />}
                  style={isSelected ? { borderColor: 'var(--of-color-primary)' } : undefined}
                >
                  <Typography.Paragraph type="secondary" style={{ minHeight: 22 }}>
                    {item.description || '—'}
                  </Typography.Paragraph>
                  <Typography.Text style={{ display: 'block' }} type="secondary">
                    {hasVersion
                      ? t('clients.workflow.currentVersion', { version: item.currentVersion })
                      : t('clients.workflow.noPublishedVersion')}
                  </Typography.Text>
                  <Typography.Text type="secondary" style={{ display: 'block', fontSize: 12 }}>
                    {item.definitionId}
                  </Typography.Text>
                  <div style={{ marginTop: 12 }}>
                    <Button
                      type={isSelected ? 'default' : 'primary'}
                      size="small"
                      disabled={!hasVersion || !canBind}
                      onClick={() =>
                        onSelect({
                          definitionId: item.definitionId,
                          version: item.currentVersion,
                          workflowName: item.workflowName,
                        })
                      }
                    >
                      {isSelected
                        ? t('clients.workflow.selected', {
                            name: item.workflowName,
                            version: item.currentVersion,
                          })
                        : t('clients.workflow.select')}
                    </Button>
                  </div>
                </Card>
              </Col>
            );
          })}
        </Row>
      ) : (
        <EmptyState description={t('clients.workflow.empty')} />
      )}
    </Space>
  );
}
