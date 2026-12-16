import { useState } from 'react'
import { Alert, App, Button, DatePicker, Dropdown, Empty, Form, Input, InputNumber, Modal, Segmented, Select, Space, Spin, Switch, Tag, Typography } from 'antd'
import SimpleList from '@/components/SimpleList'
import { FieldTimeOutlined, LinkOutlined, MailOutlined, PlusOutlined, RiseOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import dayjs, { type Dayjs } from 'dayjs'
import { boostNews, createNewsLink, getDigestSchedule, getNews, previewDigest, previewLink, saveDigestSchedule, sendDigest, type DigestSchedule, type NewsItem } from '@/api/news'
import { createPage } from '@/api/pages'
import type { Site } from '@/api/sites'
import UserPicker from '@/pages/admin/userGroups/UserPicker'
import { useApiMutation } from '@/hooks/useApiMutation'

function NewsLinkModal({ site, onClose }: { site: Site; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [url, setUrl] = useState('https://')
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const fetchPreview = useApiMutation(() => previewLink(url), {
    onSuccess: (p) => {
      if (p.title && !title) setTitle(p.title)
      if (p.description && !description) setDescription(p.description)
    },
  })
  const create = useApiMutation(() => createNewsLink(site.id, { url, title, description: description || undefined }), {
    successMessage: t('news.linkPosted'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['news'] })
      onClose()
    },
  })
  return (
    <Modal open title={t('news.addLink')} onCancel={onClose} onOk={() => create.mutate()} okText={t('news.post')} confirmLoading={create.isPending} okButtonProps={{ disabled: !title.trim() || !/^https?:\/\/.+/.test(url) }}>
      <Form layout="vertical">
        <Form.Item label={t('pages.pane.url')} required>
          <Space.Compact style={{ width: '100%' }}>
            <Input value={url} onChange={(e) => setUrl(e.target.value)} type="url" />
            <Button loading={fetchPreview.isPending} onClick={() => fetchPreview.mutate()}>{t('news.fetch')}</Button>
          </Space.Compact>
        </Form.Item>
        <Form.Item label={t('pages.pane.title')} required><Input value={title} maxLength={255} onChange={(e) => setTitle(e.target.value)} /></Form.Item>
        <Form.Item label={t('pages.pane.description')}><Input.TextArea rows={3} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} /></Form.Item>
      </Form>
    </Modal>
  )
}

function BoostModal({ news, onClose }: { news: NewsItem; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [order, setOrder] = useState(1)
  const [until, setUntil] = useState<Dayjs | null>(dayjs().add(7, 'day'))
  const save = useApiMutation((on: boolean) => boostNews(news.pageId, on ? order : null, on && until ? until.toISOString() : null), {
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['news'] })
      onClose()
    },
  })
  return (
    <Modal open title={t('news.boost')} onCancel={onClose} footer={[
      news.boosted && <Button key="off" onClick={() => save.mutate(false)}>{t('news.unboost')}</Button>,
      <Button key="on" type="primary" disabled={!until} loading={save.isPending} onClick={() => save.mutate(true)}>{t('common.save')}</Button>,
    ]}>
      <Form layout="vertical">
        <Form.Item label={t('news.boostOrder')}><InputNumber min={1} max={100} value={order} onChange={(v) => setOrder(v ?? 1)} /></Form.Item>
        <Form.Item label={t('news.boostUntil')}><DatePicker showTime value={until} onChange={setUntil} disabledDate={(d) => d.isBefore(dayjs(), 'day')} /></Form.Item>
      </Form>
    </Modal>
  )
}

function DigestModal({ site, news, onClose }: { site: Site; news: NewsItem[]; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [subject, setSubject] = useState(t('news.digestSubject', { site: site.title }))
  const [intro, setIntro] = useState('')
  const [pageIds, setPageIds] = useState<string[]>(news.slice(0, 5).map((n) => n.pageId))
  const [userIds, setUserIds] = useState<string[]>([])
  const [html, setHtml] = useState<string | null>(null)
  const input = { siteId: site.id, subject, intro, pageIds, userIds }
  const preview = useApiMutation(() => previewDigest(input), { onSuccess: setHtml })
  const send = useApiMutation(() => sendDigest(input), {
    onSuccess: (n) => {
      message.success(t('news.digestSent', { count: n }))
      onClose()
    },
  })
  return (
    <Modal open width={760} title={t('news.digest')} onCancel={onClose} footer={[
      <Button key="p" onClick={() => preview.mutate()} loading={preview.isPending}>{t('news.preview')}</Button>,
      <Button key="s" type="primary" disabled={pageIds.length === 0 || userIds.length === 0} loading={send.isPending} onClick={() => send.mutate()}>{t('news.send')}</Button>,
    ]}>
      <Form layout="vertical">
        <Form.Item label={t('news.subject')} required><Input value={subject} maxLength={255} onChange={(e) => setSubject(e.target.value)} /></Form.Item>
        <Form.Item label={t('news.intro')}><Input.TextArea rows={3} maxLength={4000} value={intro} onChange={(e) => setIntro(e.target.value)} /></Form.Item>
        <Form.Item label={t('news.choose')}>
          <SimpleList size="small" dataSource={news} renderItem={(n) => (
            <SimpleList.Item>
              <label><input type="checkbox" checked={pageIds.includes(n.pageId)} onChange={(e) => setPageIds(e.target.checked ? [...pageIds, n.pageId] : pageIds.filter((x) => x !== n.pageId))} /> {n.title}</label>
            </SimpleList.Item>
          )} />
        </Form.Item>
        <Form.Item label={t('news.recipients')} extra={t('news.recipientsHint')}><UserPicker value={userIds} onChange={setUserIds} /></Form.Item>
      </Form>
      {html && (
        // The preview is the server's HTML (titles and descriptions encoded there), shown isolated in a sandboxed frame.
        <iframe title={t('news.preview')} sandbox="" srcDoc={html} style={{ width: '100%', height: 320, border: '1px solid #eee', borderRadius: 6 }} />
      )}
    </Modal>
  )
}

/** SharePoint's automatic news digest (SP-149): daily or weekly at 08:00 with the news since the last one. */
function DigestScheduleModal({ site, onClose }: { site: Site; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const key = ['news', 'digest-schedule', site.id]
  const current = useQuery({ queryKey: key, queryFn: () => getDigestSchedule(site.id) })
  return (
    <Modal open width={640} title={t('news.auto.title')} onCancel={onClose} footer={null} destroyOnHidden>
      {current.isLoading ? <Spin /> : (
        <DigestScheduleForm site={site} initial={current.data ?? null} onSaved={(s) => {
          qc.setQueryData(key, s)
          message.success(t('news.auto.saved'))
          onClose()
        }} />
      )}
    </Modal>
  )
}

function DigestScheduleForm({ site, initial, onSaved }: { site: Site; initial: DigestSchedule | null; onSaved: (s: DigestSchedule) => void }) {
  const { t } = useTranslation()
  const [enabled, setEnabled] = useState(initial?.enabled ?? true)
  const [frequency, setFrequency] = useState<'daily' | 'weekly'>(initial?.frequency ?? 'weekly')
  const [dayOfWeek, setDayOfWeek] = useState(initial?.dayOfWeek ?? 1)
  const [subject, setSubject] = useState(initial?.subject ?? t('news.digestSubject', { site: site.title }))
  const [intro, setIntro] = useState(initial?.intro ?? '')
  const [userIds, setUserIds] = useState<string[]>(initial?.userIds ?? [])
  const save = useApiMutation(
    () => saveDigestSchedule(site.id, { enabled, frequency, dayOfWeek, subject, intro, userIds, groupIds: initial?.groupIds ?? [] }),
    { onSuccess: onSaved },
  )
  return (
    <Form layout="vertical" onFinish={() => save.mutate()}>
      <Alert type="info" showIcon title={t('news.auto.hint')} style={{ marginBottom: 16 }} />
      <Form.Item>
        <Space>
          <Switch checked={enabled} onChange={setEnabled} aria-label={t('news.auto.on')} />
          <span>{t('news.auto.on')}</span>
        </Space>
      </Form.Item>
      <Space wrap size={16} align="start">
        <Form.Item label={t('news.auto.frequency')}>
          <Segmented value={frequency} onChange={(v) => setFrequency(v as 'daily' | 'weekly')}
            options={[{ value: 'daily', label: t('news.auto.daily') }, { value: 'weekly', label: t('news.auto.weekly') }]} />
        </Form.Item>
        {frequency === 'weekly' && (
          <Form.Item label={t('news.auto.day')}>
            <Select value={dayOfWeek} onChange={setDayOfWeek} style={{ width: 160 }}
              options={[1, 2, 3, 4, 5, 6, 0].map((d) => ({ value: d, label: dayjs().day(d).format('dddd') }))} />
          </Form.Item>
        )}
      </Space>
      <Form.Item label={t('news.subject')} required><Input value={subject} maxLength={255} onChange={(e) => setSubject(e.target.value)} /></Form.Item>
      <Form.Item label={t('news.intro')}><Input.TextArea rows={3} maxLength={4000} value={intro} onChange={(e) => setIntro(e.target.value)} /></Form.Item>
      <Form.Item label={t('news.recipients')} extra={t('news.recipientsHint')}><UserPicker value={userIds} onChange={setUserIds} initialUsers={initial?.users} /></Form.Item>
      {initial?.enabled && initial.nextRunAt && <Typography.Paragraph type="secondary">{t('news.auto.next', { date: dayjs(initial.nextRunAt).format('L LT') })}</Typography.Paragraph>}
      {initial?.lastSentAt && <Typography.Paragraph type="secondary">{t('news.auto.last', { date: dayjs(initial.lastSentAt).format('L LT') })}</Typography.Paragraph>}
      <Button type="primary" htmlType="submit" loading={save.isPending} disabled={!subject.trim() || (enabled && userIds.length === 0)}>{t('common.save')}</Button>
    </Form>
  )
}

/** The site's news (spec 6.5): news pages and links, boosting, adding news, digests. */
export default function NewsScreen({ site, create = false }: { site: Site; create?: boolean }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [linkOpen, setLinkOpen] = useState(false)
  const [boosting, setBoosting] = useState<NewsItem | null>(null)
  const [digest, setDigest] = useState(false)
  const [schedule, setSchedule] = useState(false)
  const news = useQuery({ queryKey: ['news', 'site', site.id], queryFn: () => getNews({ source: 'site', siteIds: [site.id], take: 50 }) })
  const newPage = useApiMutation(() => createPage(site.id, { title: t('news.untitled'), layout: 'article', isNews: true }), {
    onSuccess: (p) => navigate(`/sites/${site.alias}/pages/${p.id}?edit=1`, { replace: create }),
  })
  const canEdit = site.rights.editPages
  return (
    <Space orientation="vertical" size={12} style={{ width: '100%' }}>
      <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
        <Typography.Title level={3} style={{ margin: 0 }}>{t('pages.webParts.news')}</Typography.Title>
        {canEdit && (
          <Space wrap>
            <Dropdown menu={{ items: [
              { key: 'p', label: t('news.addPage'), onClick: () => newPage.mutate() },
              { key: 'l', icon: <LinkOutlined />, label: t('news.addLink'), onClick: () => setLinkOpen(true) },
            ] }}>
              <Button type="primary" icon={<PlusOutlined />} loading={newPage.isPending}>{t('news.add')}</Button>
            </Dropdown>
            <Button icon={<MailOutlined />} disabled={(news.data ?? []).length === 0} onClick={() => setDigest(true)}>{t('news.digest')}</Button>
            <Button icon={<FieldTimeOutlined />} onClick={() => setSchedule(true)}>{t('news.auto.title')}</Button>
          </Space>
        )}
      </Space>
      {create && canEdit && !newPage.isPending && !newPage.isSuccess && <Button onClick={() => newPage.mutate()}>{t('news.addPage')}</Button>}
      {news.isLoading ? <Spin /> : (news.data ?? []).length === 0 ? <Empty description={t('news.empty')} /> : (
        <SimpleList
          dataSource={news.data}
          renderItem={(n) => (
            <SimpleList.Item actions={canEdit ? [<Button key="b" size="small" icon={<RiseOutlined />} onClick={() => setBoosting(n)}>{n.boosted ? t('news.boosted') : t('news.boost')}</Button>] : undefined}>
              <SimpleList.Item.Meta
                title={n.isLink && n.linkUrl ? <a href={n.linkUrl} target="_blank" rel="noopener noreferrer">{n.title} <LinkOutlined /></a> : <Link to={`/sites/${site.alias}/pages/${n.pageId}`}>{n.title}</Link>}
                description={<Space size={6} wrap>{n.boosted && <Tag color="gold">{t('news.boosted')}</Tag>}{n.authorName}{n.publishedAt && ` · ${dayjs(n.publishedAt).format('L LT')}`}</Space>}
              />
            </SimpleList.Item>
          )}
        />
      )}
      {linkOpen && <NewsLinkModal site={site} onClose={() => setLinkOpen(false)} />}
      {boosting && <BoostModal news={boosting} onClose={() => setBoosting(null)} />}
      {digest && news.data && <DigestModal site={site} news={news.data} onClose={() => setDigest(false)} />}
      {schedule && <DigestScheduleModal site={site} onClose={() => setSchedule(false)} />}
    </Space>
  )
}
