import { Alert, Card, Checkbox, Col, DatePicker, Empty, Pagination, Row, Segmented, Select, Space, Spin, Tabs, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import dayjs from 'dayjs'
import { unifiedSearch, type SearchResult, type UnifiedSearchQuery } from '@/api/unifiedSearch'
import PageHeader from '@/components/PageHeader'
import SiteSearchBox from './SiteSearchBox'

const PAGE_SIZE = 20

function ResultLink({ r }: { r: SearchResult }) {
  // Highlighted HTML comes from the server: the text is HTML-encoded there and only <mark> is added.
  const title = r.titleHtml ? <span dangerouslySetInnerHTML={{ __html: r.titleHtml }} /> : r.title
  return /^https?:/.test(r.url) ? (
    <a href={r.url} target="_blank" rel="noopener noreferrer">
      {title}
    </a>
  ) : (
    <Link to={r.url}>{title}</Link>
  )
}

/** BlueSite unified search results (spec 6.8): verticals, scope, refiners, bookmarks, highlighted snippets. */
export default function SearchScreen() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const q = params.get('q') ?? ''
  const scope = (params.get('scope') as UnifiedSearchQuery['scope'] | null) ?? 'all'
  const siteId = params.get('siteId') ?? undefined
  const vertical = params.get('v') ?? 'all'
  const page = Number(params.get('page') ?? 1)
  const sort = (params.get('sort') as UnifiedSearchQuery['sort'] | null) ?? 'relevance'
  const from = params.get('from') ?? undefined
  const to = params.get('to') ?? undefined
  const query: UnifiedSearchQuery = {
    q,
    scope,
    siteId,
    vertical,
    kinds: params.getAll('kind'),
    siteFilter: params.getAll('site'),
    authorId: params.get('author') ?? undefined,
    modifiedFrom: from,
    modifiedTo: to,
    sort,
    page,
    pageSize: PAGE_SIZE,
  }
  const result = useQuery({ queryKey: ['unified-search', params.toString()], queryFn: () => unifiedSearch(query), enabled: q.trim().length > 0 })
  const set = (changes: Record<string, string | string[] | undefined>) => {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(changes)) {
      next.delete(k)
      if (Array.isArray(v)) v.forEach((x) => next.append(k, x))
      else if (v) next.set(k, v)
    }
    if (!('page' in changes)) next.delete('page')
    setParams(next)
  }
  const data = result.data
  const refiner = (name: string, param: string, label: (value: string, text: string) => string) => {
    const items = data?.refiners[name] ?? []
    if (items.length === 0) return null
    return (
      <Card size="small" title={t(`siteSearch.refiners.${name}`)} key={name}>
        <Checkbox.Group
          value={params.getAll(param)}
          // The author refiner keeps one person (the API filters by one author).
          onChange={(v) => set({ [param]: param === 'author' ? (v as string[]).slice(-1) : (v as string[]) })}
          className="bs-search-refiner"
          options={items.map((i) => ({ value: i.value, label: `${label(i.value, i.label)} (${i.count})` }))}
        />
      </Card>
    )
  }

  return (
    <>
      <PageHeader title={t('siteSearch.title')} />
      <Space wrap style={{ marginBottom: 12 }}>
        <SiteSearchBox key={q} initial={q} siteId={scope === 'all' ? undefined : siteId} className="bs-search-wide" />
        {siteId && (
          <Segmented
            value={scope}
            onChange={(v) => set({ scope: String(v) })}
            options={[
              { value: 'site', label: t('siteSearch.scopes.site') },
              { value: 'hub', label: t('siteSearch.scopes.hub') },
              { value: 'all', label: t('siteSearch.scopes.all') },
            ]}
          />
        )}
        <Select
          value={sort}
          onChange={(v) => set({ sort: v })}
          style={{ width: 170 }}
          aria-label={t('siteSearch.sort.label')}
          options={[
            { value: 'relevance', label: t('siteSearch.sort.relevance') },
            { value: 'modified', label: t('siteSearch.sort.modified') },
          ]}
        />
        <DatePicker.RangePicker
          allowEmpty={[true, true]}
          value={[from ? dayjs(from) : null, to ? dayjs(to) : null]}
          onChange={(r) => set({ from: r?.[0]?.format('YYYY-MM-DD'), to: r?.[1]?.format('YYYY-MM-DD') })}
          placeholder={[t('siteSearch.modifiedFrom'), t('siteSearch.modifiedTo')]}
        />
      </Space>
      {!q.trim() ? (
        <Empty description={t('siteSearch.empty')} />
      ) : (
        <>
          <Tabs
            activeKey={vertical}
            onChange={(v) => set({ v, kind: undefined })}
            items={(data?.verticals ?? []).map((v) => ({ key: v.key, label: v.builtIn ? t(`siteSearch.verticals.${v.key}`) : v.name }))}
          />
          {result.isError && <Alert type="error" showIcon title={t('siteSearch.failed')} />}
          <Row gutter={16}>
            <Col xs={24} md={6}>
              <Space orientation="vertical" style={{ width: '100%' }}>
                {refiner('kind', 'kind', (v) => t(`siteSearch.kinds.${v}`))}
                {refiner('site', 'site', (_, text) => text)}
                {refiner('author', 'author', (_, text) => text)}
              </Space>
            </Col>
            <Col xs={24} md={18}>
              {result.isLoading ? (
                <Spin />
              ) : (
                <>
                  {(data?.bookmarks ?? []).map((b) => (
                    <Card key={b.id} size="small" className="bs-search-bookmark">
                      <Tag color="gold">{t(b.kind === 'bookmark' ? 'siteSearch.bookmark' : `siteSearch.answer.${b.kind}`)}</Tag>
                      {b.kind === 'bookmark' ? (
                        <a href={b.url} target="_blank" rel="noopener noreferrer">
                          <strong>{b.title}</strong>
                        </a>
                      ) : (
                        <strong>{b.kind === 'acronym' ? `${b.title}: ${b.standsFor}` : b.title}</strong>
                      )}
                      {b.description && (
                        <div style={{ whiteSpace: 'pre-line' }}>
                          <Typography.Text type={b.kind === 'qna' ? undefined : 'secondary'}>{b.description}</Typography.Text>
                        </div>
                      )}
                      {b.kind !== 'bookmark' && b.url && (
                        <a href={b.url} target="_blank" rel="noopener noreferrer">
                          {t('siteSearch.learnMore')}
                        </a>
                      )}
                    </Card>
                  ))}
                  <Typography.Text type="secondary">
                    {(data?.total ?? 0) > 1000 ? t('siteSearch.countMore') : t('siteSearch.count', { count: data?.total ?? 0 })}
                  </Typography.Text>
                  <SimpleList
                    dataSource={data?.results ?? []}
                    locale={{ emptyText: t('siteSearch.noResults') }}
                    renderItem={(r) => (
                      <SimpleList.Item key={`${r.kind}:${r.id}`}>
                        <SimpleList.Item.Meta
                          title={
                            <Space wrap>
                              <Tag>{t(`siteSearch.kinds.${r.kind}`)}</Tag>
                              <ResultLink r={r} />
                            </Space>
                          }
                          description={
                            <>
                              {r.snippet && <div className="bs-search-snippet" dangerouslySetInnerHTML={{ __html: r.snippet }} />}
                              <Typography.Text type="secondary">
                                {[r.siteTitle, r.authorName, r.modifiedAt ? dayjs(r.modifiedAt).format('L') : null].filter(Boolean).join(' · ')}
                              </Typography.Text>
                            </>
                          }
                        />
                      </SimpleList.Item>
                    )}
                  />
                  {(data?.total ?? 0) > PAGE_SIZE && (
                    <Pagination
                      current={page}
                      pageSize={PAGE_SIZE}
                      total={Math.min(data?.total ?? 0, 1000)}
                      showSizeChanger={false}
                      onChange={(p) => set({ page: String(p) })}
                    />
                  )}
                </>
              )}
            </Col>
          </Row>
        </>
      )}
    </>
  )
}
