import { useState } from 'react'
import { Avatar, Button, Card, Col, Empty, Input, Row, Segmented, Skeleton, Space, Tag, Typography } from 'antd'
import { PlusOutlined, StarFilled } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { listSites, siteKeys, type SiteCard } from '@/api/sites'
import PageHeader from '@/components/PageHeader'
import CreateSiteModal from '@/features/sites/CreateSiteModal'
import { useEntitlements } from '@/features/sites/hooks'
import { themeVariables } from '@/features/sites/siteLinks'

type Kind = 'frequent' | 'followed' | 'all'

function SiteCardView({ site }: { site: SiteCard }) {
  const { t } = useTranslation()
  return (
    <Link to={`/sites/${site.alias}`} style={{ display: 'block', height: '100%' }}>
      <Card hoverable className="bs-site-card" styles={{ body: { padding: 12 } }} style={themeVariables(site.themePalette)}>
        <div className="bs-site-card-banner" style={{ margin: -12, marginBottom: 12, borderRadius: '8px 8px 0 0' }}>
          {site.logoUrl ? (
            <img src={site.logoUrl} alt="" style={{ maxHeight: 36, maxWidth: 120, objectFit: 'contain' }} />
          ) : (
            <Avatar shape="square" style={{ background: 'var(--site-on-primary)', color: 'var(--site-primary)' }}>
              {site.title.slice(0, 2).toUpperCase()}
            </Avatar>
          )}
        </div>
        <Space direction="vertical" size={2} style={{ width: '100%' }}>
          <Typography.Text strong ellipsis={{ tooltip: site.title }}>
            {site.following && <StarFilled style={{ color: '#d48806', marginInlineEnd: 4 }} aria-label={t('sites.following')} />}
            {site.title}
          </Typography.Text>
          <Space size={4} wrap>
            <Tag>{t(`sites.types.${site.type}`)}</Tag>
            {site.isHub && <Tag color="purple">{t('sites.hub')}</Tag>}
          </Space>
          {site.description && (
            <Typography.Paragraph type="secondary" ellipsis={{ rows: 2 }} style={{ margin: 0, fontSize: 12 }}>
              {site.description}
            </Typography.Paragraph>
          )}
        </Space>
      </Card>
    </Link>
  )
}

/** BlueSite start page (S-703, S-116 in Phase 1): sites I visit, follow, can open; "Tạo site". */
export default function SitesStartPage() {
  const { t } = useTranslation()
  const entitlements = useEntitlements()
  const [kind, setKind] = useState<Kind>('frequent')
  const [query, setQuery] = useState('')
  const [creating, setCreating] = useState(false)
  const sites = useQuery({ queryKey: siteKeys.list(kind, query), queryFn: () => listSites(kind, query || undefined) })

  return (
    <>
      <PageHeader
        title={t('sites.start.title')}
        description={t('sites.start.description')}
        extra={
          <Space wrap>
            <Link to="/sites/requests">
              <Button>{t('sites.requests.mine')}</Button>
            </Link>
            {entitlements.data?.canAdministerSites && (
              <Link to="/sites/admin/requests">
                <Button>{t('sites.requests.pendingTitle')}</Button>
              </Link>
            )}
            {entitlements.data?.canCreateSites && (
              <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
                {t('sites.create.button')}
              </Button>
            )}
          </Space>
        }
      />
      <Space wrap style={{ marginBottom: 16 }}>
        <Segmented<Kind>
          value={kind}
          onChange={setKind}
          options={[
            { value: 'frequent', label: t('sites.start.frequent') },
            { value: 'followed', label: t('sites.start.followed') },
            { value: 'all', label: t('sites.start.all') },
          ]}
        />
        <Input.Search allowClear placeholder={t('sites.start.search')} onSearch={setQuery} style={{ width: 260 }} />
      </Space>
      {sites.isLoading ? (
        <Skeleton active />
      ) : (sites.data ?? []).length === 0 ? (
        <Empty description={t(`sites.start.empty.${kind}`)} />
      ) : (
        <Row gutter={[16, 16]}>
          {sites.data!.map((s) => (
            <Col key={s.id} xs={24} sm={12} md={8} xl={6}>
              <SiteCardView site={s} />
            </Col>
          ))}
        </Row>
      )}
      <CreateSiteModal open={creating} onClose={() => setCreating(false)} />
    </>
  )
}
