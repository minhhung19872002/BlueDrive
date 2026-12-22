import { useState } from 'react'
import { Alert, Button, Card, Checkbox, Col, DatePicker, Form, Input, Popconfirm, Result, Row, Select, Skeleton, Space, Table, Tag, Typography } from 'antd'
import { DownloadOutlined, FileZipOutlined, SafetyOutlined, SearchOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router-dom'
import {
  exportCase,
  getCase,
  holdCase,
  saveCase,
  searchCase,
  setCaseClosed,
  type CaseDetail,
  type CaseExport,
  type CaseHit,
  type CaseHold,
  type CaseQuery,
  type CaseRef,
} from '@/api/ediscovery'
import { getErrorMessage } from '@/api/errors'
import { getReportDownloadUrl } from '@/api/monitoring'
import { openSignedUrl } from '@/api/operations'
import { listAllWorkspaces } from '@/api/workspaces'
import PageHeader from '@/components/PageHeader'
import JobStatusTag from '@/features/ops/JobStatusTag'
import { isJobActive } from '@/features/ops/utils'
import { useApiMutation } from '@/hooks/useApiMutation'
import UserPicker from '@/pages/admin/userGroups/UserPicker'
import { formatBytes, formatDateTime } from '@/utils/format'

interface Conditions extends Omit<CaseQuery, 'from' | 'to'> {
  dates?: [Dayjs | null, Dayjs | null] | null
}

/** Several spaces or drives of the organisation, searched on the server. */
function SpacesSelect({ initial, value, onChange, id }: { initial: CaseRef[]; value?: string[]; onChange?: (v: string[]) => void; id?: string }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const [known, setKnown] = useState(() => new Map(initial.map((w) => [w.id, w.name])))
  const list = useQuery({ queryKey: ['retention-workspaces', q, true], queryFn: () => listAllWorkspaces({ q: q || undefined, page: 1, pageSize: 30 }) })
  const options = new Map([...(value ?? []).map((v) => [v, known.get(v) ?? v] as const), ...(list.data?.items ?? []).map((w) => [w.id, w.name] as const)])
  return (
    <Select
      id={id}
      mode="multiple"
      allowClear
      showSearch
      filterOption={false}
      onSearch={setQ}
      loading={list.isFetching}
      placeholder={t('retention.pickSpace')}
      value={value}
      onChange={(v: string[]) => {
        setKnown(new Map([...known, ...options]))
        onChange?.(v)
      }}
      options={[...options].map(([v, label]) => ({ value: v, label }))}
    />
  )
}

function CaseScreen({ detail }: { detail: CaseDetail }) {
  const { t } = useTranslation()
  const [form] = Form.useForm<Conditions>()
  const open = !detail.closedAt
  const [page, setPage] = useState(1)
  // Nothing is searched until the person asks for it: each search is logged.
  const [run, setRun] = useState(0)
  const [versions, setVersions] = useState(false)
  const key = ['ediscovery', detail.id]
  const results = useQuery({ queryKey: ['ediscovery-results', detail.id, run, page], queryFn: () => searchCase(detail.id, page, 50), enabled: open && run > 0, retry: false })

  const search = useApiMutation(
    ({ dates, ...v }: Conditions) =>
      saveCase(detail.id, {
        name: detail.name,
        description: detail.description,
        query: { ...v, from: dates?.[0]?.format('YYYY-MM-DD') ?? null, to: dates?.[1]?.format('YYYY-MM-DD') ?? null },
      }),
    {
      invalidate: [key],
      onSuccess: () => {
        setPage(1)
        setRun((n) => n + 1)
      },
    },
  )
  const hold = useApiMutation(() => holdCase(detail.id), {
    invalidate: [key, ['holds']],
    successMessage: ({ placed }) => t('ediscovery.held', { count: placed }),
  })
  const start = useApiMutation(() => exportCase(detail.id, versions), { invalidate: [key], successMessage: t('ediscovery.exportStarted') })
  const close = useApiMutation((closed: boolean) => setCaseClosed(detail.id, closed), { invalidate: [key, ['ediscovery'], ['holds']] })
  const download = useApiMutation(async (id: string) => openSignedUrl((await getReportDownloadUrl(id)).url))

  const q = detail.query
  const initial: Conditions = {
    keywords: q.keywords ?? '',
    userIds: q.userIds,
    workspaceIds: q.workspaceIds,
    extensions: q.extensions,
    includeDeleted: q.includeDeleted,
    dates: q.from || q.to ? [q.from ? dayjs(q.from) : null, q.to ? dayjs(q.to) : null] : null,
  }

  return (
    <>
      <PageHeader
        title={detail.name}
        description={detail.description || undefined}
        extra={
          open ? (
            <Popconfirm title={t('ediscovery.closeConfirm')} onConfirm={() => close.mutate(true)}>
              <Button loading={close.isPending}>{t('ediscovery.close')}</Button>
            </Popconfirm>
          ) : (
            <Button loading={close.isPending} onClick={() => close.mutate(false)}>
              {t('ediscovery.reopen')}
            </Button>
          )
        }
      />
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Link to="/admin/ediscovery">{t('ediscovery.back')}</Link>
        {open ? (
          <Alert type="warning" showIcon title={t('ediscovery.notice')} />
        ) : (
          <Alert type="info" showIcon title={t('ediscovery.closedNotice', { at: formatDateTime(detail.closedAt!), by: detail.closedByName ?? '—' })} />
        )}
        <Card title={t('ediscovery.conditions')}>
          <Form form={form} layout="vertical" initialValues={initial} disabled={!open} onFinish={(v) => search.mutate(v)}>
            <Row gutter={16}>
              <Col xs={24} lg={12}>
                <Form.Item name="keywords" label={t('ediscovery.keywords')} extra={t('ediscovery.keywordsHint')}>
                  <Input.TextArea rows={5} maxLength={5000} />
                </Form.Item>
              </Col>
              <Col xs={24} lg={12}>
                <Form.Item name="userIds" label={t('ediscovery.people')} extra={t('ediscovery.peopleHint')}>
                  <UserPicker initialUsers={detail.users} />
                </Form.Item>
                <Form.Item name="workspaceIds" label={t('ediscovery.spaces')}>
                  <SpacesSelect initial={detail.workspaces} />
                </Form.Item>
              </Col>
              <Col xs={24} md={12}>
                <Form.Item name="dates" label={t('ediscovery.dates')}>
                  <DatePicker.RangePicker allowEmpty style={{ width: '100%' }} />
                </Form.Item>
              </Col>
              <Col xs={24} md={12}>
                <Form.Item name="extensions" label={t('ediscovery.extensions')}>
                  <Select mode="tags" tokenSeparators={[',', ' ']} open={false} suffixIcon={null} placeholder="docx, pdf" />
                </Form.Item>
              </Col>
            </Row>
            <Form.Item name="includeDeleted" valuePropName="checked">
              <Checkbox>{t('ediscovery.includeDeleted')}</Checkbox>
            </Form.Item>
            <Button type="primary" htmlType="submit" icon={<SearchOutlined />} loading={search.isPending}>
              {t('ediscovery.search')}
            </Button>
          </Form>
        </Card>
        {open && run > 0 && (
          <Card title={t('ediscovery.results')}>
            {results.isError ? (
              <Alert type="error" showIcon title={getErrorMessage(results.error)} />
            ) : (
              <>
                <Space wrap style={{ marginBottom: 12 }}>
                  <Typography.Text strong>{t('ediscovery.found', { count: results.data?.total ?? 0, size: formatBytes(results.data?.totalBytes ?? 0) })}</Typography.Text>
                  <Checkbox checked={versions} onChange={(e) => setVersions(e.target.checked)}>
                    {t('ops.dataExport.includeVersions')}
                  </Checkbox>
                  <Button icon={<FileZipOutlined />} disabled={!results.data?.total} loading={start.isPending} onClick={() => start.mutate()}>
                    {t('ediscovery.export')}
                  </Button>
                </Space>
                <Table<CaseHit>
                  rowKey="fileId"
                  size="small"
                  loading={results.isFetching}
                  dataSource={results.data?.items ?? []}
                  scroll={{ x: 'max-content' }}
                  locale={{ emptyText: t('ediscovery.noResults') }}
                  pagination={{ current: page, pageSize: 50, total: results.data?.total ?? 0, showSizeChanger: false, onChange: setPage }}
                  columns={[
                    {
                      title: t('ediscovery.file'),
                      key: 'name',
                      render: (_, h) => (
                        <div style={{ maxWidth: 360 }}>
                          <Typography.Text ellipsis={{ tooltip: h.name }}>{h.name}</Typography.Text>
                          <br />
                          <Typography.Text type="secondary" ellipsis={{ tooltip: true }}>
                            {[h.workspaceName, h.path].filter(Boolean).join(' / ')}
                          </Typography.Text>
                        </div>
                      ),
                    },
                    {
                      title: t('ediscovery.where'),
                      dataIndex: 'location',
                      render: (v: CaseHit['location']) => <Tag color={v === 'live' ? 'green' : 'orange'}>{t(`ediscovery.location.${v}`)}</Tag>,
                    },
                    { title: t('ediscovery.owner'), dataIndex: 'ownerName', render: (v?: string) => v ?? '—' },
                    { title: t('ediscovery.modified'), dataIndex: 'modifiedAt', render: (v: string) => formatDateTime(v) },
                    { title: t('spaceTrash.size'), dataIndex: 'sizeBytes', render: (v: number) => formatBytes(v) },
                  ]}
                />
              </>
            )}
          </Card>
        )}
        <Card
          title={t('ediscovery.holds')}
          extra={
            open && (
              <Button icon={<SafetyOutlined />} disabled={q.userIds.length + q.workspaceIds.length === 0} loading={hold.isPending} onClick={() => hold.mutate()}>
                {t('ediscovery.placeHolds')}
              </Button>
            )
          }
        >
          <Typography.Paragraph type="secondary">{t('ediscovery.holdsHint')}</Typography.Paragraph>
          <Table<CaseHold>
            rowKey="id"
            size="small"
            dataSource={detail.holds}
            pagination={false}
            scroll={{ x: 'max-content' }}
            locale={{ emptyText: t('retention.noHolds') }}
            columns={[
              { title: t('retention.scope'), dataIndex: 'scopeName' },
              { title: t('ediscovery.created'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v) },
              {
                title: t('common.status'),
                key: 'status',
                render: (_, h) => (h.releasedAt ? <Tag>{t('ediscovery.released', { at: formatDateTime(h.releasedAt) })}</Tag> : <Tag color="red">{t('retention.holdActive')}</Tag>),
              },
            ]}
          />
        </Card>
        <Card title={t('ediscovery.exports')}>
          <Typography.Paragraph type="secondary">{t('ediscovery.exportsHint')}</Typography.Paragraph>
          <Table<CaseExport>
            rowKey="id"
            size="small"
            dataSource={detail.exports}
            pagination={false}
            scroll={{ x: 'max-content' }}
            locale={{ emptyText: t('ediscovery.noExports') }}
            columns={[
              { title: t('ediscovery.created'), key: 'created', render: (_, e) => `${e.requestedByName ?? '—'} · ${formatDateTime(e.createdAt)}` },
              { title: t('ops.dataExport.includeVersions'), dataIndex: 'includeVersions', render: (v: boolean) => (v ? t('common.yes') : t('common.no')) },
              { title: t('common.status'), key: 'status', render: (_, e) => <JobStatusTag status={e.status} /> },
              {
                title: '',
                key: 'download',
                render: (_, e) =>
                  e.mine &&
                  e.status === 'succeeded' && (
                    <Button size="small" icon={<DownloadOutlined />} loading={download.isPending && download.variables === e.id} onClick={() => download.mutate(e.id)}>
                      {t('ops.report.download')}
                    </Button>
                  ),
              },
            ]}
          />
        </Card>
      </Space>
    </>
  )
}

/** One eDiscovery case: its conditions and what they find, the holds and the packages handed over. */
export default function EdiscoveryCasePage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const detail = useQuery({
    queryKey: ['ediscovery', id],
    queryFn: () => getCase(id),
    refetchInterval: (query) => (query.state.data?.exports.some((e) => isJobActive(e.status)) ? 3_000 : false),
  })
  if (detail.isError)
    return <Result status="warning" title={getErrorMessage(detail.error)} extra={<Link to="/admin/ediscovery">{t('ediscovery.back')}</Link>} />
  if (!detail.data) return <Skeleton active />
  return <CaseScreen key={id} detail={detail.data} />
}
