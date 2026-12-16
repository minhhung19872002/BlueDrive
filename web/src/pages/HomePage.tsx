import { useMemo, useState, type ReactNode } from 'react'
import { Alert, Button, Card, Col, Empty, Progress, Row, Segmented, Select, Skeleton, Space, Table, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import {
  CrownOutlined,
  DeleteOutlined,
  FolderOutlined,
  ShareAltOutlined,
  StarOutlined,
  TeamOutlined,
  UploadOutlined,
} from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import type { ColumnsType } from 'antd/es/table'
import { useTranslation } from 'react-i18next'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { getGroupDashboard, getPersonalDashboard } from '@/api/dashboards'
import { listRecent } from '@/api/drive'
import { getMyActivity } from '@/api/insights'
import { listSharedWithMe } from '@/api/sharing'
import { qk } from '@/api/queryKeys'
import { getErrorMessage } from '@/api/errors'
import { qko } from '@/api/queryKeys.ops'
import FileTypeIcon from '@/features/drive/components/FileTypeIcon'
import { useUploadLauncher } from '@/features/drive/upload/useUploadLauncher'
import MediaTypePie from '@/features/ops/MediaTypePie'
import ShareTooltip from '@/features/ops/ShareTooltip'
import { bytesTick, DASHBOARD_BUCKETS, MEDIA_COLORS, SERIES_COLOR, SERIES_COLOR_2, usageColor } from '@/features/ops/utils'
import { useAuthStore } from '@/stores/auth'
import type { DriveItem } from '@/types/drive'
import type { FolderUsage, GroupDashboard, GroupLink, RecentDoc } from '@/types/ops'
import { extensionOf, formatBytes, formatDateTime, percentOf } from '@/utils/format'

const DASH_STALE = 60_000

/** Rounded shares can add up to 100.1%: keep the axis fixed at 0–100. */
const PERCENT_TICKS = [0, 25, 50, 75, 100]

function truncate(text: string, max = 22): string {
  return text.length > max ? `${text.slice(0, max - 1)}…` : text
}

/** Quick filters of the recent files on Home, as on OneDrive's Home (OD-001). */
const FILE_KINDS = {
  word: ['doc', 'docx', 'docm', 'dot', 'dotx', 'odt', 'rtf'],
  excel: ['xls', 'xlsx', 'xlsm', 'xlsb', 'xlt', 'xltx', 'ods', 'csv'],
  powerpoint: ['ppt', 'pptx', 'pptm', 'pps', 'ppsx', 'pot', 'potx', 'odp'],
  pdf: ['pdf'],
} as const
type FileKind = 'all' | keyof typeof FILE_KINDS

function ofKind(item: DriveItem, kind: Exclude<FileKind, 'all'>) {
  const ext = (item.extension ?? extensionOf(item.name) ?? '').replace(/^\./, '').toLowerCase()
  return item.type === 'file' && (FILE_KINDS[kind] as readonly string[]).includes(ext)
}

const asRecentDoc = (i: DriveItem): RecentDoc => ({
  id: i.id,
  name: i.name,
  mediaType: i.mediaType ?? 'other',
  ownerName: i.createdByName ?? '',
  workspaceName: null,
  workspaceId: i.workspaceId,
  sizeBytes: i.sizeBytes,
  modifiedAt: i.updatedAt ?? i.createdAt,
})

function RecentTable({ rows, showGroup, loading, emptyText }: { rows: RecentDoc[]; showGroup: boolean; loading: boolean; emptyText?: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const columns: ColumnsType<RecentDoc> = [
    {
      title: t('dash.col.name'),
      dataIndex: 'name',
      render: (name: string, r) => (
        <Space size={8}>
          <FileTypeIcon type="file" mediaType={r.mediaType} extension={extensionOf(name)} size={18} />
          <Link to={`/files/${r.id}`} onClick={(e) => e.stopPropagation()}>
            {name}
          </Link>
        </Space>
      ),
    },
    showGroup
      ? {
          title: t('dash.col.group'),
          dataIndex: 'workspaceName',
          render: (v: string | null, r) => (
            <Link to={`/workspaces/${r.workspaceId}`} onClick={(e) => e.stopPropagation()}>
              {v}
            </Link>
          ),
        }
      : { title: t('dash.col.owner'), dataIndex: 'ownerName' },
    { title: t('dash.col.size'), dataIndex: 'sizeBytes', align: 'right', render: (v: number) => formatBytes(v) },
    {
      title: t('dash.col.modifiedAt'),
      dataIndex: 'modifiedAt',
      render: (v: string, r) => (
        <Space orientation="vertical" size={0}>
          <span>{formatDateTime(v)}</span>
          {showGroup && r.ownerName && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {r.ownerName}
            </Typography.Text>
          )}
        </Space>
      ),
    },
  ]
  return (
    <Table<RecentDoc>
      rowKey="id"
      size="small"
      columns={columns}
      dataSource={rows}
      loading={loading}
      pagination={false}
      scroll={{ x: 'max-content' }}
      onRow={(r) => ({ onClick: () => navigate(`/files/${r.id}`), style: { cursor: 'pointer' } })}
      locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={emptyText ?? t('dash.noRecent')} /> }}
    />
  )
}

function TopFoldersChart({ folders }: { folders: FolderUsage[] }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  if (folders.length === 0) {
    return <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('dash.noFolders')} style={{ padding: '32px 0' }} />
  }
  const height = Math.max(220, folders.length * 34 + 40)
  return (
    <div style={{ width: '100%', height }}>
      <ResponsiveContainer>
        <BarChart data={folders} layout="vertical" margin={{ left: 8, right: 16, top: 8, bottom: 8 }}>
          <CartesianGrid strokeDasharray="3 3" horizontal={false} />
          <XAxis type="number" tickFormatter={bytesTick} fontSize={11} />
          <YAxis type="category" dataKey="name" width={150} fontSize={12} tickFormatter={(v: string) => truncate(v, 18)} />
          <Tooltip
            cursor={{ fill: 'rgba(11,83,148,0.06)' }}
            labelFormatter={(_, payload) => (payload?.[0]?.payload as FolderUsage | undefined)?.path ?? ''}
            formatter={(value, _name, item) => [
              `${formatBytes(Number(value ?? 0))} · ${t('dash.fileCount', { count: (item.payload as FolderUsage).files })}`,
              t('dash.used'),
            ]}
          />
          <Bar
            dataKey="bytes"
            name={t('dash.used')}
            fill={SERIES_COLOR}
            radius={[0, 4, 4, 0]}
            style={{ cursor: 'pointer' }}
            onClick={(_, index) => {
              const f = folders[index]
              if (f) navigate(`/my-drive?folder=${f.id}`)
            }}
            isAnimationActive={false}
          />
        </BarChart>
      </ResponsiveContainer>
      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
        {t('dash.clickFolderHint')}
      </Typography.Text>
    </div>
  )
}

function GroupLinksCard({ title, icon, count, groups }: { title: string; icon: ReactNode; count: number; groups: GroupLink[] }) {
  const { t } = useTranslation()
  return (
    <Card
      size="small"
      title={
        <Space>
          {icon}
          {title}
          <Tag color="blue">{count}</Tag>
        </Space>
      }
      style={{ height: '100%' }}
    >
      {groups.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('dash.noGroups')} />
      ) : (
        <SimpleList<GroupLink>
          size="small"
          dataSource={groups}
          style={{ maxHeight: 260, overflowY: 'auto' }}
          renderItem={(g) => {
            const pct = percentOf(g.usedBytes, g.quotaBytes)
            return (
              <SimpleList.Item>
                <div style={{ width: '100%', minWidth: 0 }}>
                  <Space size={4} wrap>
                    <Link to={`/workspaces/${g.id}`}>{g.name}</Link>
                    {g.isLocked && <Tag color="red">{t('dash.locked')}</Tag>}
                    {g.role && <Tag>{t(`dash.roles.${g.role}`)}</Tag>}
                  </Space>
                  <Progress percent={pct} size="small" strokeColor={usageColor(pct)} format={(p) => `${p}%`} />
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('dash.usedOf', { used: formatBytes(g.usedBytes), total: formatBytes(g.quotaBytes) })}
                  </Typography.Text>
                </div>
              </SimpleList.Item>
            )
          }}
        />
      )}
    </Card>
  )
}

function GroupSection({ data, loading }: { data: GroupDashboard | undefined; loading: boolean }) {
  const { t } = useTranslation()
  const [selected, setSelected] = useState<string | undefined>()

  const groups = useMemo(() => data?.groups ?? [], [data])
  const leaderGroups = groups.filter((g) => g.isOwner || g.role === 'owner')

  const usageData = groups.map((g) => ({ id: g.id, name: g.name, used: g.usedBytes, quota: g.quotaBytes }))

  // 100% stacked bar: each bucket stored as a percentage, raw bytes kept alongside for the tooltip.
  const typeData = useMemo(
    () =>
      (data?.typesByGroup ?? []).map((g) => {
        const total = g.slices.reduce((s, x) => s + x.bytes, 0)
        const row: Record<string, number | string> = { id: g.workspaceId, name: g.name }
        DASHBOARD_BUCKETS.forEach((b) => {
          const bytes = g.slices.find((s) => s.mediaType === b)?.bytes ?? 0
          row[b] = total > 0 ? Math.round((bytes / total) * 1000) / 10 : 0
          row[`${b}Bytes`] = bytes
        })
        return row
      }),
    [data],
  )
  const usedBuckets = DASHBOARD_BUCKETS.filter((b) => typeData.some((r) => Number(r[b]) > 0))
  const selectedGroup = data?.typesByGroup.find((g) => g.workspaceId === selected)

  if (loading) return <Skeleton active paragraph={{ rows: 6 }} />
  if (!data || groups.length === 0) {
    return (
      <Card>
        <Empty description={t('empty.workspaces')} />
      </Card>
    )
  }

  const chartHeight = Math.max(200, groups.length * 40 + 60)

  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      <Row gutter={[16, 16]}>
        <Col xs={24} md={12}>
          <GroupLinksCard title={t('dash.memberOf')} icon={<TeamOutlined />} count={data.memberOf} groups={groups} />
        </Col>
        <Col xs={24} md={12}>
          <GroupLinksCard title={t('dash.leaderOf')} icon={<CrownOutlined />} count={data.leaderOf} groups={leaderGroups} />
        </Col>
      </Row>
      <Row gutter={[16, 16]}>
        <Col xs={24} xl={12}>
          <Card size="small" title={t('dash.groupUsageChart')}>
            <div style={{ width: '100%', height: chartHeight }}>
              <ResponsiveContainer>
                <BarChart data={usageData} layout="vertical" margin={{ left: 8, right: 16, top: 8, bottom: 8 }}>
                  <CartesianGrid strokeDasharray="3 3" horizontal={false} />
                  <XAxis type="number" tickFormatter={bytesTick} fontSize={11} />
                  <YAxis type="category" dataKey="name" width={150} fontSize={12} tickFormatter={(v: string) => truncate(v, 18)} />
                  <Tooltip formatter={(value, name) => [formatBytes(Number(value ?? 0)), name]} />
                  <Legend wrapperStyle={{ fontSize: 12 }} />
                  <Bar dataKey="used" name={t('dash.used')} fill={SERIES_COLOR} radius={[0, 4, 4, 0]} isAnimationActive={false} />
                  <Bar dataKey="quota" name={t('dash.quota')} fill={SERIES_COLOR_2} radius={[0, 4, 4, 0]} isAnimationActive={false} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </Card>
        </Col>
        <Col xs={24} xl={12}>
          <Card
            size="small"
            title={t('dash.groupTypesChart')}
            extra={
              <Select
                allowClear
                size="small"
                style={{ minWidth: 160, maxWidth: 220 }}
                placeholder={t('dash.pickGroup')}
                value={selected}
                onChange={setSelected}
                options={groups.map((g) => ({ value: g.id, label: g.name }))}
              />
            }
          >
            {selectedGroup ? (
              <>
                <Typography.Text strong>{selectedGroup.name}</Typography.Text>
                <MediaTypePie slices={selectedGroup.slices} height={Math.max(260, chartHeight - 24)} />
              </>
            ) : usedBuckets.length === 0 ? (
              <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('dash.noFiles')} style={{ padding: '32px 0' }} />
            ) : (
              <div style={{ width: '100%', height: chartHeight }}>
                <ResponsiveContainer>
                  <BarChart data={typeData} layout="vertical" margin={{ left: 8, right: 16, top: 8, bottom: 8 }}>
                    <CartesianGrid strokeDasharray="3 3" horizontal={false} />
                    <XAxis type="number" domain={[0, 100]} ticks={PERCENT_TICKS} allowDataOverflow tickFormatter={(v: number) => `${v}%`} fontSize={11} />
                    <YAxis type="category" dataKey="name" width={150} fontSize={12} tickFormatter={(v: string) => truncate(v, 18)} />
                    <Tooltip content={<ShareTooltip />} cursor={{ fill: 'rgba(0, 0, 0, 0.04)' }} />
                    <Legend wrapperStyle={{ fontSize: 12 }} iconType="circle" />
                    {usedBuckets.map((b) => (
                      <Bar key={b} dataKey={b} stackId="types" name={t(`mediaType.${b}`)} fill={MEDIA_COLORS[b]} isAnimationActive={false} />
                    ))}
                  </BarChart>
                </ResponsiveContainer>
              </div>
            )}
          </Card>
        </Col>
      </Row>
      <Card size="small" title={t('dash.recentGroupDocs')}>
        <RecentTable rows={data.recent} showGroup loading={false} />
      </Card>
    </Space>
  )
}

/** "For you" on OneDrive's Home (OD-001): the files people shared with you lately; hidden when there are none. */
function ForYouCard() {
  const { t } = useTranslation()
  const shared = useQuery({
    queryKey: [...qk.sharedWithMe, 'for-you'],
    queryFn: () => listSharedWithMe({ page: 1, pageSize: 12 }),
    staleTime: DASH_STALE,
  })
  const items = (shared.data?.items ?? []).filter((s) => s.item.type === 'file').slice(0, 4)
  if (items.length === 0) return null
  return (
    <Card title={t('dash.forYou')}>
      <Row gutter={[12, 12]}>
        {items.map((s) => (
          <Col key={s.shareId} xs={24} sm={12} xl={6}>
            <Link to={`/files/${s.item.id}`} className="bd-for-you">
              <FileTypeIcon type="file" mediaType={s.item.mediaType ?? undefined} extension={s.item.extension ?? extensionOf(s.item.name)} size={28} />
              <span className="bd-for-you-text">
                <Typography.Text strong ellipsis={{ tooltip: s.item.name }}>
                  {s.item.name}
                </Typography.Text>
                <Typography.Text type="secondary" ellipsis style={{ fontSize: 12 }}>
                  {t('dash.sharedByOn', { name: s.sharedByName, date: formatDateTime(s.sharedAt) })}
                </Typography.Text>
              </span>
            </Link>
          </Col>
        ))}
      </Row>
    </Card>
  )
}

/** OD-176: other people's recent changes to your own files; hidden when there are none. */
function MyActivityCard() {
  const { t } = useTranslation()
  const activity = useQuery({ queryKey: ['my-activity'], queryFn: () => getMyActivity(8), staleTime: DASH_STALE })
  const rows = activity.data ?? []
  if (rows.length === 0) return null
  return (
    <Card title={t('dash.myActivity')}>
      <SimpleList
        size="small"
        dataSource={rows}
        renderItem={(a) => (
          <SimpleList.Item>
            <Space size={8} wrap style={{ minWidth: 0 }}>
              <Typography.Text strong>{a.fullName || a.username}</Typography.Text>
              <Tag>{t(`ops.auditAction.${a.action}`)}</Tag>
              {a.resourceId ? (
                <Link to={a.resourceType === 'folder' ? `/my-drive?folder=${a.resourceId}` : `/files/${a.resourceId}`} className="bd-activity-name">
                  {a.resourceName}
                </Link>
              ) : (
                <span className="bd-activity-name">{a.resourceName}</span>
              )}
              <Typography.Text type="secondary">{formatDateTime(a.occurredAt)}</Typography.Text>
            </Space>
          </SimpleList.Item>
        )}
      />
    </Card>
  )
}

/** Home: personal dashboard (#63–66) + group dashboard (#67–70). */
/** A guest from outside has no drive or Spaces: their start page is what is shared with them. */
export default function HomePage() {
  const guest = useAuthStore((s) => s.user?.isGuest)
  return guest ? <Navigate to="/shared" replace /> : <HomeContent />
}

function HomeContent() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const user = useAuthStore((s) => s.user)
  const name = user?.fullName || user?.username || ''
  const { pickAndUpload } = useUploadLauncher()

  const personal = useQuery({ queryKey: qko.personalDashboard, queryFn: getPersonalDashboard, staleTime: DASH_STALE })
  const group = useQuery({ queryKey: qko.groupDashboard, queryFn: getGroupDashboard, staleTime: DASH_STALE })
  const p = personal.data
  const [kind, setKind] = useState<FileKind>('all')
  // A type filter looks through the files opened or changed lately (the Recent page), not only the ten newest.
  const recentFiles = useQuery({ queryKey: qk.recent, queryFn: () => listRecent(100), enabled: kind !== 'all' })
  const recentRows = useMemo(
    () => (kind === 'all' ? (p?.recent ?? []) : (recentFiles.data ?? []).filter((i) => ofKind(i, kind)).slice(0, 10).map(asRecentDoc)),
    [kind, p?.recent, recentFiles.data],
  )

  const usedBytes = p?.usedBytes ?? user?.usedBytes ?? 0
  const quotaBytes = p?.quotaBytes ?? user?.quotaBytes ?? 0
  const percent = p?.percent ?? percentOf(usedBytes, quotaBytes)

  const quickLinks = [
    { key: 'my', path: '/my-drive', label: t('menu.myDrive'), icon: <FolderOutlined />, count: p?.myFiles },
    { key: 'shared', path: '/shared', label: t('menu.shared'), icon: <ShareAltOutlined />, count: p?.sharedWithMe },
    { key: 'starred', path: '/starred', label: t('menu.starred'), icon: <StarOutlined />, count: p?.starred },
    { key: 'trash', path: '/trash', label: t('menu.trash'), icon: <DeleteOutlined />, count: p?.inTrash },
  ]

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card className="bd-welcome-card">
        <Typography.Title level={3} style={{ marginTop: 0 }}>
          {t('home.welcome', { name })}
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
          {t('home.welcomeDescription')}
        </Typography.Paragraph>
      </Card>

      {personal.isError && <Alert type="error" showIcon title={getErrorMessage(personal.error)} />}

      <Row gutter={[16, 16]}>
        <Col xs={24} lg={8}>
          <Card title={t('home.storageCard')} style={{ height: '100%' }}>
            <div style={{ textAlign: 'center' }}>
              <Progress
                type="dashboard"
                percent={Math.min(100, percent)}
                strokeColor={usageColor(percent)}
                format={() => `${percent.toLocaleString('vi-VN')}%`}
              />
            </div>
            <Typography.Paragraph style={{ textAlign: 'center', marginBottom: 0 }}>
              {t('dash.usedOf', { used: formatBytes(usedBytes), total: formatBytes(quotaBytes) })}
            </Typography.Paragraph>
            {percent >= 80 && (
              <Alert
                style={{ marginTop: 12 }}
                type={percent >= 100 ? 'error' : 'warning'}
                showIcon
                title={t(percent >= 100 ? 'dash.quotaExceeded' : 'dash.quotaWarning')}
              />
            )}
          </Card>
        </Col>
        <Col xs={24} lg={16}>
          <Card title={t('home.quickLinks')} style={{ height: '100%' }}>
            <Row gutter={[12, 12]}>
              {quickLinks.map((l) => (
                <Col key={l.key} xs={12} sm={8} md={8} xl={8}>
                  <Card size="small" hoverable onClick={() => navigate(l.path)} className="bd-dash-quick">
                    <Space orientation="vertical" size={2} style={{ width: '100%' }}>
                      <Typography.Text type="secondary">
                        {l.icon} {l.label}
                      </Typography.Text>
                      <Typography.Title level={3} style={{ margin: 0 }}>
                        {personal.isLoading ? '…' : (l.count ?? 0).toLocaleString('vi-VN')}
                      </Typography.Title>
                    </Space>
                  </Card>
                </Col>
              ))}
              <Col xs={12} sm={8} md={8} xl={8}>
                <Card size="small" hoverable onClick={() => void pickAndUpload(false)} className="bd-dash-quick">
                  <Space orientation="vertical" size={2} style={{ width: '100%' }}>
                    <Typography.Text type="secondary">
                      <UploadOutlined /> {t('header.upload')}
                    </Typography.Text>
                    <Button type="primary" size="small" icon={<UploadOutlined />}>
                      {t('dash.uploadNow')}
                    </Button>
                  </Space>
                </Card>
              </Col>
            </Row>
          </Card>
        </Col>
      </Row>

      <ForYouCard />
      <MyActivityCard />

      <Row gutter={[16, 16]}>
        <Col xs={24} xl={10}>
          <Card title={t('dash.byType')} style={{ height: '100%' }}>
            {personal.isLoading ? <Skeleton active /> : <MediaTypePie slices={p?.byType ?? []} />}
          </Card>
        </Col>
        <Col xs={24} xl={14}>
          <Card title={t('dash.topFolders')} style={{ height: '100%' }}>
            {personal.isLoading ? <Skeleton active /> : <TopFoldersChart folders={p?.topFolders ?? []} />}
          </Card>
        </Col>
      </Row>

      <Card title={t('dash.recentDocs')}>
        <div className="bd-home-filter">
          <Segmented<FileKind>
            size="small"
            value={kind}
            onChange={setKind}
            options={(['all', 'word', 'excel', 'powerpoint', 'pdf'] as const).map((k) => ({ value: k, label: t(`dash.fileKind.${k}`) }))}
          />
        </div>
        <RecentTable
          rows={recentRows}
          showGroup={false}
          loading={kind === 'all' ? personal.isLoading : recentFiles.isLoading}
          emptyText={kind === 'all' ? undefined : t('dash.noRecentOfKind')}
        />
      </Card>

      <Typography.Title level={4} style={{ margin: 0 }}>
        <TeamOutlined /> {t('dash.groupSection')}
      </Typography.Title>
      {group.isError ? (
        <Alert type="error" showIcon title={getErrorMessage(group.error)} />
      ) : (
        <GroupSection data={group.data} loading={group.isLoading} />
      )}
    </Space>
  )
}
