import { useMemo, useState } from 'react'
import { Alert, App, Button, Card, DatePicker, Descriptions, Empty, Result, Select, Space, Spin, Table, Tag, Typography } from 'antd'
import { HistoryOutlined } from '@ant-design/icons'
import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query'
import dayjs, { type Dayjs } from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import { Bar, BarChart, Cell, ResponsiveContainer, Tooltip as ChartTooltip, XAxis, YAxis } from 'recharts'
import { restoreChanges, restoreDays, restorePreview, restoreToPoint, type RestoreChange } from '@/api/drive'
import { getErrorMessage, showApiError } from '@/api/errors'
import { qk } from '@/api/queryKeys'
import PageHeader from '@/components/PageHeader'
import { useMyWorkspaces } from '@/features/drive/hooks'
import { useAuthStore } from '@/stores/auth'
import { formatDateTime, parseUtc } from '@/utils/format'

const DAYS = 30
const PRESETS = [
  { key: 'yesterday', days: 1 },
  { key: 'week', days: 7 },
  { key: 'twoWeeks', days: 14 },
  { key: 'threeWeeks', days: 21 },
] as const
type Preset = (typeof PRESETS)[number]['key'] | 'custom'

/** "Restore your OneDrive" (OD-098) and, with ?workspace=, "Restore this library" (SP-271): everything as it was at a moment of the last 30 days. */
export default function RestorePage() {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const qc = useQueryClient()
  const [search] = useSearchParams()
  const personalId = useAuthStore((s) => s.user?.personalWorkspaceId ?? null)
  const workspaceId = search.get('workspace') ?? personalId
  const mine = workspaceId === personalId
  const workspaces = useMyWorkspaces()
  const name = workspaces.data?.find((w) => w.id === workspaceId)?.name ?? ''
  // ?at= : the moment before a detected attack (OD-184), from its notification.
  const given = search.get('at') ? dayjs(search.get('at')) : null
  const [preset, setPreset] = useState<Preset | null>(given?.isValid() ? 'custom' : null)
  const [at, setAt] = useState<Dayjs | null>(given?.isValid() ? given : null)
  const [run, setRun] = useState<{ active: boolean; done: number; failed: number; names: string[] } | null>(null)
  const key = qk.pointRestore(workspaceId ?? '')

  const days = useQuery({ queryKey: [...key, 'days'], queryFn: () => restoreDays(workspaceId!), enabled: !!workspaceId, retry: false })
  const changes = useInfiniteQuery({
    queryKey: [...key, 'changes'],
    enabled: !!workspaceId,
    retry: false,
    initialPageParam: null as number | null,
    queryFn: ({ pageParam }) => restoreChanges(workspaceId!, pageParam),
    getNextPageParam: (last) => last.nextBefore ?? undefined,
  })
  const point = at?.toISOString() ?? null
  const preview = useQuery({ queryKey: [...key, 'preview', point], queryFn: () => restorePreview(workspaceId!, point!), enabled: !!workspaceId && !!point && !run?.active, retry: false })

  const chart = useMemo(() => {
    const counts = new Map((days.data ?? []).map((d) => [d.day, d.changes]))
    return Array.from({ length: DAYS + 1 }, (_, i) => {
      const day = dayjs().subtract(DAYS - i, 'day')
      return { day: day.format('YYYY-MM-DD'), label: day.format('D MMM'), changes: counts.get(day.format('YYYY-MM-DD')) ?? 0 }
    })
  }, [days.data])

  const pick = (moment: Dayjs | null, from: Preset | null) => {
    const oldest = dayjs().subtract(DAYS, 'day')
    setPreset(from)
    setAt(moment && moment.isBefore(oldest) ? oldest : moment)
    setRun(null)
  }

  const restore = async () => {
    if (!workspaceId || !point) return
    let done = 0
    setRun({ active: true, done, failed: 0, names: [] })
    try {
      for (;;) {
        const r = await restoreToPoint(workspaceId, point)
        done += r.done
        const more = r.more && r.done > 0
        setRun({ active: more, done, failed: r.failed, names: r.failedNames })
        if (!more) break
      }
    } catch (e) {
      setRun(done > 0 ? { active: false, done, failed: 0, names: [] } : null)
      showApiError(e)
    }
    await Promise.all([qk.drive, qk.workspaces, qk.me].map((queryKey) => qc.invalidateQueries({ queryKey })))
  }
  const confirm = () =>
    modal.confirm({
      title: t('restore.confirmTitle', { time: at!.format('L LT') }),
      content: t('restore.confirm'),
      okText: t('restore.run'),
      cancelText: t('common.cancel'),
      onOk: () => void restore(),
    })

  if (!workspaceId || days.isError)
    return <Result status="403" title={t('auth.forbiddenTitle')} subTitle={days.isError ? getErrorMessage(days.error) : t('restore.notAllowed')} />

  const p = preview.data
  const parts = p ? (['toTrash', 'fromTrash', 'moved', 'renamed', 'content'] as const).filter((k) => p[k] > 0) : []
  const undone = (c: RestoreChange) => !!at && parseUtc(c.occurredAt).isAfter(at)
  const rows = changes.data?.pages.flatMap((x) => x.items) ?? []
  return (
    <>
      <PageHeader title={mine ? t('restore.titleMine') : t('restore.titleSpace', { name })} description={t('restore.hint')} />
      <Space orientation="vertical" size={16} style={{ width: '100%' }}>
        {search.get('reason') === 'ransomware' && !run && <Alert type="error" showIcon title={t('restore.attack')} description={t('restore.attackHint')} />}
        <Card size="small">
          <Space wrap align="center">
            <Typography.Text strong>{t('restore.when')}</Typography.Text>
            <Select
              style={{ width: 220 }}
              aria-label={t('restore.when')}
              placeholder={t('restore.when')}
              value={preset}
              disabled={run?.active}
              onChange={(v: Preset) => pick(v === 'custom' ? at : dayjs().subtract(PRESETS.find((x) => x.key === v)!.days, 'day'), v)}
              options={[...PRESETS.map((x) => ({ value: x.key as Preset, label: t(`restore.${x.key}`) })), { value: 'custom' as Preset, label: t('restore.custom') }]}
            />
            {preset === 'custom' ? (
              <DatePicker
                showTime={{ format: 'HH:mm' }}
                format="L LT"
                style={{ width: 230 }}
                aria-label={t('restore.custom')}
                value={at}
                disabled={run?.active}
                onChange={(d) => pick(d, 'custom')}
                disabledDate={(d) => d.isAfter(dayjs(), 'day') || d.isBefore(dayjs().subtract(DAYS, 'day'), 'day')}
              />
            ) : (
              at && <Typography.Text type="secondary">{at.format('L LT')}</Typography.Text>
            )}
            <Button type="primary" icon={<HistoryOutlined />} disabled={!parts.length || run?.active} loading={run?.active} onClick={confirm}>
              {t('restore.run')}
            </Button>
          </Space>
          {run ? (
            <Alert
              style={{ marginTop: 12 }}
              type={run.active ? 'info' : run.failed ? 'warning' : 'success'}
              showIcon
              title={t(run.active ? 'restore.running' : 'restore.done', { count: run.done })}
              description={
                !run.active && run.failed > 0 ? (
                  <>
                    {t('restore.failed', { count: run.failed })}
                    {run.names.length > 0 && <div>{run.names.join(', ')}</div>}
                  </>
                ) : undefined
              }
            />
          ) : preview.isError ? (
            <Alert style={{ marginTop: 12 }} type="error" showIcon title={getErrorMessage(preview.error)} />
          ) : (
            at && (
              <Spin spinning={preview.isFetching}>
                <div style={{ marginTop: 12, minHeight: 48 }}>
                  {p && parts.length > 0 && (
                    <Descriptions
                      style={{ marginBottom: p.unavailable > 0 ? 12 : 0 }}
                      size="small"
                      column={{ xs: 1, sm: 2, lg: 5 }}
                      title={t('restore.preview')}
                      items={parts.map((k) => ({ key: k, label: t(`restore.p.${k}`), children: p[k] }))}
                    />
                  )}
                  {p && parts.length === 0 && <Typography.Text type="secondary">{t('restore.nothing')}</Typography.Text>}
                  {p && p.unavailable > 0 && <Alert type="warning" showIcon title={t('restore.unavailable', { count: p.unavailable })} />}
                </div>
              </Spin>
            )
          )}
        </Card>
        <Card size="small" title={t('restore.chart')} loading={days.isLoading}>
          <div style={{ width: '100%', height: 160 }} role="img" aria-label={t('restore.chart')}>
            <ResponsiveContainer>
              <BarChart data={chart} margin={{ top: 4, right: 8, bottom: 0, left: 0 }}>
                <XAxis dataKey="label" fontSize={12} tickLine={false} stroke="var(--bd-text-2)" />
                <YAxis allowDecimals={false} width={36} fontSize={12} tickLine={false} stroke="var(--bd-text-2)" />
                <ChartTooltip cursor={false} contentStyle={{ background: 'var(--bd-surface)', borderColor: 'var(--bd-border)' }} formatter={(v) => [v, t('restore.changes')]} />
                <Bar dataKey="changes" radius={[3, 3, 0, 0]} maxBarSize={20} isAnimationActive={false}>
                  {chart.map((d) => (
                    <Cell key={d.day} fill="var(--bd-primary)" fillOpacity={at && !dayjs(d.day).isBefore(at, 'day') ? 1 : 0.35} />
                  ))}
                </Bar>
              </BarChart>
            </ResponsiveContainer>
          </div>
        </Card>
        <Card size="small" title={t('restore.list')} styles={{ body: { padding: 0 } }}>
          <Typography.Paragraph type="secondary" style={{ margin: 12 }}>
            {t('restore.listHint')}
          </Typography.Paragraph>
          <Table<RestoreChange>
            rowKey="seq"
            size="small"
            loading={changes.isLoading}
            dataSource={rows}
            pagination={false}
            scroll={{ x: 'max-content' }}
            rowClassName={(c) => (undone(c) ? 'bd-restore-undone' : '')}
            locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('restore.noChanges')} /> }}
            columns={[
              {
                title: t('restore.col.change'),
                key: 'op',
                width: 210,
                render: (_, c) => (
                  <Space size={4}>
                    {t(`restore.op.${c.op}`)}
                    {undone(c) && <Tag color="blue">{t('restore.undone')}</Tag>}
                  </Space>
                ),
              },
              {
                title: t('restore.col.item'),
                key: 'name',
                render: (_, c) => (
                  <div style={{ maxWidth: 420 }}>
                    <Typography.Text ellipsis title={c.name ?? undefined}>
                      {c.name}
                    </Typography.Text>
                    {c.op === 'rename' && c.previousName && (
                      <Typography.Text type="secondary" ellipsis style={{ display: 'block' }}>
                        {t('restore.was', { name: c.previousName })}
                      </Typography.Text>
                    )}
                  </div>
                ),
              },
              { title: t('restore.col.by'), key: 'by', width: 180, render: (_, c) => c.by ?? '—' },
              { title: t('restore.col.time'), key: 'time', width: 170, render: (_, c) => formatDateTime(c.occurredAt) },
              {
                key: 'pick',
                width: 140,
                render: (_, c) => (
                  // One millisecond before: the change itself is undone too.
                  <Button type="link" size="small" disabled={run?.active} aria-label={`${t('restore.undoFrom')}: ${c.name ?? ''}`} onClick={() => pick(parseUtc(c.occurredAt).subtract(1, 'ms'), 'custom')}>
                    {t('restore.undoFrom')}
                  </Button>
                ),
              },
            ]}
          />
          {changes.hasNextPage && (
            <div style={{ textAlign: 'center', padding: 12 }}>
              <Button loading={changes.isFetchingNextPage} onClick={() => void changes.fetchNextPage()}>
                {t('restore.more')}
              </Button>
            </div>
          )}
        </Card>
      </Space>
    </>
  )
}
