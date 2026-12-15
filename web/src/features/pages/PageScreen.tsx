import { useEffect, useRef, useState } from 'react'
import { Alert, App, Button, Drawer, Dropdown, Form, Input, Modal, QRCode, Result, Select, Skeleton, Space, Switch, Table, Tag, Tooltip, Typography } from 'antd'
import { AddonInput } from '@/components/WithAddon'
import SimpleList from '@/components/SimpleList'
import {
  BookOutlined,
  BookFilled,
  CommentOutlined,
  EditOutlined,
  EyeOutlined,
  HistoryOutlined,
  LikeFilled,
  LikeOutlined,
  LinkOutlined,
  MoreOutlined,
  QrcodeOutlined,
  ReadOutlined,
} from '@ant-design/icons'
import ImmersiveReader from './ImmersiveReader'
import { readableBlocks } from './readableBlocks'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { isAxiosError } from 'axios'
import { useTranslation } from 'react-i18next'
import { sendReadTime } from '@/api/analytics'
import PageAnalyticsDrawer from '@/features/analytics/PageAnalyticsDrawer'
import { useNavigate, useSearchParams } from 'react-router-dom'
import {
  addPageComment,
  comparePageVersions,
  copyPage,
  decideApproval,
  deletePage,
  emailPage,
  getPage,
  likePage,
  listPageComments,
  listPageLikes,
  listPageVersions,
  pageKeys,
  recordPageView,
  restorePageVersion,
  savePageAsTemplate,
  savePageForLater,
  setHomePage,
  setPageNews,
  unpublishPage,
  updatePageDetails,
  type Page,
  type PageDiff,
  type PageVersion,
} from '@/api/pages'
import { getSiteNavigation, listSites, saveSiteNavigation, siteKeys, type NavigationNode, type NavigationNodeInput, type Site } from '@/api/sites'
import { lookupUsers as searchUsers } from '@/api/users'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'
import PageTranslationsBar from './PageTranslationsBar'
import PageEditor from './PageEditor'
import PageRenderer from './PageRenderer'

function VersionsDrawer({ page, open, onClose }: { page: Page; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const [picked, setPicked] = useState<string[]>([])
  const [diff, setDiff] = useState<PageDiff | null>(null)
  const versions = useQuery({ queryKey: pageKeys.versions(page.summary.id), queryFn: () => listPageVersions(page.summary.id), enabled: open })
  const restore = useApiMutation((v: PageVersion) => restorePageVersion(page.summary.id, v.id), {
    successMessage: (r) => t('pages.versions.restored', { version: r.version }),
    invalidate: [pageKeys.all],
  })
  const compare = async () => {
    const [a, b] = picked
    const list = versions.data ?? []
    const older = list.findIndex((v) => v.id === a) > list.findIndex((v) => v.id === b) ? a! : b!
    setDiff(await comparePageVersions(page.summary.id, older, older === a ? b! : a!))
  }
  return (
    <Drawer open={open} onClose={onClose} size={640} title={t('pages.versions.title')}>
      <Space style={{ marginBottom: 8 }}>
        <Button disabled={picked.length !== 2} onClick={() => void compare()}>
          {t('pages.versions.compare')}
        </Button>
        <Typography.Text type="secondary">{t('pages.versions.pickTwo')}</Typography.Text>
      </Space>
      <Table<PageVersion>
        size="small"
        rowKey="id"
        loading={versions.isLoading}
        dataSource={versions.data ?? []}
        pagination={false}
        rowSelection={{ selectedRowKeys: picked, onChange: (k) => setPicked((k as string[]).slice(-2)) }}
        columns={[
          { title: t('pages.versions.version'), dataIndex: 'version', width: 120, render: (v: string, r) => <Space size={4} wrap>{v}{r.isPublished && <Tag color="green">{t('pages.status.published')}</Tag>}</Space> },
          { title: t('pages.versions.by'), dataIndex: 'createdByName' },
          { title: t('pages.versions.when'), dataIndex: 'createdAt', width: 150, render: (v: string) => <span style={{ whiteSpace: 'nowrap' }}>{formatDateTime(v)}</span> },
          { title: t('pages.versions.comment'), dataIndex: 'comment', ellipsis: true },
          {
            key: 'restore',
            render: (_: unknown, r) =>
              page.rights.edit && !r.isPublished ? (
                <Button size="small" onClick={() => restore.mutate(r)}>
                  {t('pages.versions.restore')}
                </Button>
              ) : null,
          },
        ]}
      />
      {diff && (
        <div style={{ marginTop: 16 }}>
          <Typography.Title level={5}>{t('pages.versions.diffTitle', { from: diff.from, to: diff.to })}</Typography.Title>
          {diff.titleChanged && <Alert type="info" title={t('pages.versions.titleChanged', { from: diff.fromTitle, to: diff.toTitle })} style={{ marginBottom: 8 }} />}
          {diff.changes.length === 0 ? (
            <Typography.Text type="secondary">{t('pages.versions.noChanges')}</Typography.Text>
          ) : (
            <SimpleList
              size="small"
              dataSource={diff.changes}
              renderItem={(c) => (
                <SimpleList.Item>
                  <Space orientation="vertical" style={{ width: '100%' }}>
                    <Space>
                      <Tag color={c.kind === 'added' ? 'green' : c.kind === 'removed' ? 'red' : 'blue'}>{t(`pages.versions.kinds.${c.kind}`)}</Tag>
                      {t(`pages.webParts.${c.type}`, { defaultValue: c.type })}
                    </Space>
                    {c.before && <del className="bs-diff-before">{c.before}</del>}
                    {c.after && <ins className="bs-diff-after">{c.after}</ins>}
                  </Space>
                </SimpleList.Item>
              )}
            />
          )}
        </div>
      )}
    </Drawer>
  )
}

function DetailsDrawer({ page, open, onClose }: { page: Page; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useApiMutation(
    (v: { title: string; slug: string; description?: string; commentsEnabled: boolean }) => updatePageDetails(page.summary.id, { ...v, thumbnailFileId: page.thumbnailFileId }),
    { successMessage: t('sites.settings.saved'), invalidate: [pageKeys.all], onSuccess: onClose },
  )
  return (
    <Drawer open={open} onClose={onClose} size={420} title={t('pages.details.title')} destroyOnHidden>
      <Form
        layout="vertical"
        disabled={!page.rights.edit}
        initialValues={{ title: page.summary.title, slug: page.summary.slug, description: page.summary.description, commentsEnabled: page.commentsEnabled }}
        onFinish={save.mutate}
      >
        <Form.Item name="title" label={t('pages.editor.title')} rules={[{ required: true, max: 255 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="slug" label={t('pages.details.slug')} extra={t('sites.create.addressHint')} rules={[{ required: true }]}>
          <AddonInput addonBefore={`/sites/${page.siteAlias}/pages/`} />
        </Form.Item>
        <Form.Item name="description" label={t('sites.create.description')}>
          <Input.TextArea rows={3} maxLength={2000} />
        </Form.Item>
        <Form.Item name="commentsEnabled" label={t('pages.details.comments')} valuePropName="checked">
          <Switch />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t('common.save')}
        </Button>
      </Form>
    </Drawer>
  )
}

function Comments({ page }: { page: Page }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const [mentions, setMentions] = useState<string[]>([])
  const [people, setPeople] = useState<{ value: string; label: string }[]>([])
  const comments = useQuery({ queryKey: pageKeys.comments(page.summary.id), queryFn: () => listPageComments(page.summary.id) })
  const add = useApiMutation(() => addPageComment(page.summary.id, text, mentions), {
    onSuccess: () => {
      setText('')
      setMentions([])
      void qc.invalidateQueries({ queryKey: pageKeys.all })
    },
  })
  return (
    <section id="comments" className="bs-comments" aria-label={t('pages.comments.title')}>
      <Typography.Title level={2} style={{ fontSize: 20 }}>{t('pages.comments.title')}</Typography.Title>
      {page.commentsEnabled ? (
        <Space orientation="vertical" style={{ width: '100%' }}>
          <Input.TextArea rows={3} value={text} maxLength={5000} onChange={(e) => setText(e.target.value)} placeholder={t('pages.comments.placeholder')} aria-label={t('pages.comments.placeholder')} />
          <Space wrap>
            <Select
              mode="multiple"
              style={{ minWidth: 260 }}
              placeholder={t('pages.comments.mention')}
              aria-label={t('pages.comments.mention')}
              value={mentions}
              onChange={setMentions}
              filterOption={false}
              onSearch={(q) => void searchUsers(q).then((r) => setPeople(r.map((u) => ({ value: u.id, label: u.fullName }))))}
              options={people}
            />
            <Button type="primary" disabled={!text.trim()} loading={add.isPending} onClick={() => add.mutate()}>
              {t('pages.comments.post')}
            </Button>
          </Space>
        </Space>
      ) : (
        <Typography.Text type="secondary">{t('pages.comments.off')}</Typography.Text>
      )}
      <SimpleList
        dataSource={(comments.data ?? []).filter((c) => !c.isDeleted)}
        locale={{ emptyText: t('pages.comments.empty') }}
        renderItem={(c) => (
          <SimpleList.Item>
            <SimpleList.Item.Meta title={<Space><b>{c.authorName}</b><Typography.Text type="secondary">{formatDateTime(c.createdAt)}</Typography.Text></Space>} description={<span style={{ whiteSpace: 'pre-wrap' }}>{c.content}</span>} />
          </SimpleList.Item>
        )}
      />
    </section>
  )
}

/** A page (S-205 … S-207, S-210): published version for readers, the editor for authors, versions, details, page commands, likes, comments. */
export default function PageScreen({ site, pageId }: { site: Site; pageId: string }) {
  const { t } = useTranslation()
  const { modal, message } = App.useApp()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [search, setSearch] = useSearchParams()
  // "?edit=1": a page just created opens in the editor.
  const [editing, setEditing] = useState(search.get('edit') === '1')
  const [versions, setVersions] = useState(false)
  const [details, setDetails] = useState(false)
  const [analytics, setAnalytics] = useState(false)
  const [qr, setQr] = useState(false)
  // Immersive Reader (SP-325): the text blocks taken from the page as rendered.
  const contentRef = useRef<HTMLDivElement>(null)
  const [reader, setReader] = useState<ReturnType<typeof readableBlocks> | null>(null)
  const view = useQuery({ queryKey: pageKeys.page(pageId, 'view'), queryFn: () => getPage(pageId, 'view'), retry: 0 })
  const edit = useQuery({ queryKey: pageKeys.page(pageId, 'edit'), queryFn: () => getPage(pageId, 'edit'), enabled: editing, gcTime: 0 })
  const page = view.data

  // One view per opening (analytics, S-210 "lượt xem"); the reading time (visible time only) is sent when the reader leaves (S-211).
  useEffect(() => {
    if (!page || page.showsDraft) return
    let viewId: string | null = null
    let sent = false
    let visibleSince = document.visibilityState === 'visible' ? Date.now() : null
    let readMs = 0
    const onVisibility = () => {
      if (document.visibilityState === 'visible') visibleSince = Date.now()
      else if (visibleSince !== null) {
        readMs += Date.now() - visibleSince
        visibleSince = null
      }
    }
    const finish = () => {
      if (sent || !viewId) return
      sent = true
      sendReadTime(viewId, (readMs + (visibleSince !== null ? Date.now() - visibleSince : 0)) / 1000)
    }
    void recordPageView(page.summary.id, window.innerWidth < 768 ? 'mobile' : 'desktop')
      .then((id) => (viewId = id))
      .catch(() => undefined)
    document.addEventListener('visibilitychange', onVisibility)
    window.addEventListener('pagehide', finish)
    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      window.removeEventListener('pagehide', finish)
      finish()
    }
  }, [page?.summary.id]) // eslint-disable-line react-hooks/exhaustive-deps

  const like = useApiMutation(() => likePage(pageId, !page?.likedByMe), { invalidate: [pageKeys.page(pageId, 'view')] })
  const saveLater = useApiMutation(() => savePageForLater(pageId, !page?.savedForLater), {
    successMessage: () => (page?.savedForLater ? t('pages.saved.removed') : t('pages.saved.added')),
    invalidate: [pageKeys.page(pageId, 'view'), pageKeys.saved],
  })
  const decide = useApiMutation((v: { approve: boolean; comment?: string }) => decideApproval(page!.approval!.id, v.approve, v.comment), {
    successMessage: (_, v) => (v.approve ? t('pages.approval.approved') : t('pages.approval.rejected')),
    invalidate: [pageKeys.all],
  })

  if (view.isLoading) return <Skeleton active />
  if (view.error || !page) {
    const status = isAxiosError(view.error) ? view.error.response?.status : 404
    return <Result status={status === 403 ? '403' : '404'} title={t('pages.notFound')} />
  }

  if (editing) {
    if (!edit.data) return <Skeleton active />
    return (
      <PageEditor
        site={site}
        page={edit.data}
        onExit={() => {
          setEditing(false)
          if (search.has('edit')) setSearch((prev) => (prev.delete('edit'), prev), { replace: true })
          void qc.invalidateQueries({ queryKey: pageKeys.all })
        }}
      />
    )
  }

  const ask = (approve: boolean) => {
    let note = ''
    modal.confirm({
      title: approve ? t('pages.approval.approveTitle') : t('pages.approval.rejectTitle'),
      content: <Input.TextArea rows={3} placeholder={approve ? t('pages.approval.comment') : t('pages.approval.reason')} onChange={(e) => (note = e.target.value)} />,
      onOk: () => decide.mutateAsync({ approve, comment: note || undefined }).catch(() => undefined),
    })
  }

  const copyTo = () => {
    let title = t('pages.commands.copyOf', { title: page.summary.title })
    let target = site.id
    modal.confirm({
      title: t('pages.commands.copy'),
      content: (
        <Space orientation="vertical" style={{ width: '100%' }}>
          <Input defaultValue={title} onChange={(e) => (title = e.target.value)} aria-label={t('pages.editor.title')} />
          <SiteSelect defaultValue={site.id} onChange={(v) => (target = v)} />
        </Space>
      ),
      onOk: async () => {
        const copy = await copyPage(page.summary.id, target, title)
        message.success(t('pages.commands.copied'))
        if (target === site.id) navigate(`/sites/${site.alias}/pages/${copy.id}`)
      },
    })
  }

  const sendEmail = () => {
    let ids: string[] = []
    let note = ''
    modal.confirm({
      title: t('pages.commands.email'),
      content: (
        <Space orientation="vertical" style={{ width: '100%' }}>
          <UserSelect onChange={(v) => (ids = v)} />
          <Input.TextArea rows={3} placeholder={t('pages.commands.emailMessage')} onChange={(e) => (note = e.target.value)} />
          <Typography.Text type="secondary">{t('pages.commands.emailHint')}</Typography.Text>
        </Space>
      ),
      onOk: async () => message.success(t('pages.commands.emailed', { count: await emailPage(page.summary.id, ids, note) })),
    })
  }

  const command = async (key: string) => {
    try {
      if (key === 'details') setDetails(true)
      else if (key === 'versions') setVersions(true)
      else if (key === 'analytics') setAnalytics(true)
      else if (key === 'copy') copyTo()
      else if (key === 'email') sendEmail()
      else if (key === 'qr') setQr(true)
      else if (key === 'addToNav') {
        // SharePoint's "Promote › Add page to navigation": a link to this page at the end of the site's navigation.
        const nodes = await getSiteNavigation(site.id, 'site')
        const has = (list: NavigationNode[]): boolean => list.some((n) => (n.targetKind === 'page' && n.targetId === page.summary.id) || has(n.children))
        if (has(nodes)) return void message.info(t('pages.commands.inNavigation'))
        const input = (n: NavigationNode): NavigationNodeInput => ({
          title: n.title,
          titleTranslations: n.titleTranslations,
          url: n.url,
          targetKind: n.targetKind,
          targetId: n.targetId,
          openInNewTab: n.openInNewTab,
          audiences: n.audiences,
          children: n.children.map(input),
        })
        await saveSiteNavigation(site.id, 'site', [...nodes.map(input), { title: page.summary.title, targetKind: 'page', targetId: page.summary.id, openInNewTab: false }])
        message.success(t('pages.commands.addedToNavigation'))
      }
      else if (key === 'link') {
        await navigator.clipboard.writeText(`${window.location.origin}/sites/${site.alias}/pages/${page.summary.id}`)
        message.success(t('pages.commands.linkCopied'))
      } else if (key === 'home') {
        await setHomePage(page.summary.id)
        message.success(t('pages.commands.homeSet'))
      } else if (key === 'template') {
        await savePageAsTemplate(page.summary.id, t('pages.commands.templateOf', { title: page.summary.title }))
        message.success(t('pages.commands.templateSaved'))
      } else if (key === 'news') {
        await setPageNews(page.summary.id, !page.summary.isNews)
        message.success(page.summary.isNews ? t('pages.commands.notNews') : t('pages.commands.isNews'))
      } else if (key === 'unpublish') await unpublishPage(page.summary.id)
      else if (key === 'delete')
        return modal.confirm({
          title: t('pages.commands.deleteTitle', { title: page.summary.title }),
          okButtonProps: { danger: true },
          onOk: async () => {
            await deletePage(page.summary.id)
            navigate(`/sites/${site.alias}/pages`)
          },
        })
      await qc.invalidateQueries({ queryKey: pageKeys.all })
      await qc.invalidateQueries({ queryKey: siteKeys.all })
    } catch (e) {
      message.error((isAxiosError(e) && (e.response?.data as { detail?: string })?.detail) || t('pages.commands.failed'))
    }
  }

  const s = page.summary
  return (
    <div className="bs-page-screen">
      <div className="bs-page-commands">
        <Space wrap>
          {page.rights.edit && (
            <Button type="primary" icon={<EditOutlined />} onClick={() => setEditing(true)}>
              {t('pages.commands.edit')}
            </Button>
          )}
          {page.lock && !page.lock.mine && <Tag color="orange">{t('pages.lockedBy', { name: page.lock.name })}</Tag>}
          {s.status !== 'published' && <Tag color={s.status === 'scheduled' ? 'blue' : s.status === 'pending_approval' ? 'gold' : 'default'}>{t(`pages.status.${s.status}`)}</Tag>}
          {s.scheduledAt && <Typography.Text type="secondary">{t('pages.scheduledFor', { date: formatDateTime(s.scheduledAt) })}</Typography.Text>}
          {page.hasUnpublishedChanges && <Tag>{t('pages.unpublishedChanges')}</Tag>}
          {s.isNews && <Tag color="purple">{t('pages.news')}</Tag>}
          <PageTranslationsBar site={site} page={page} />
        </Space>
        <Space wrap>
          <Tooltip title={t('pages.views', { count: page.views })}>
            {/* aria-label is ignored on a plain span: screen readers get the hidden "n views" text instead of a bare number. */}
            <span>
              <EyeOutlined aria-hidden /> <span aria-hidden="true">{page.views}</span>
              <span className="bs-sr-only">{t('pages.views', { count: page.views })}</span>
            </span>
          </Tooltip>
          <Tooltip title={t('pages.reader.title')}>
            <Button type="text" icon={<ReadOutlined />} onClick={() => setReader(readableBlocks(contentRef.current))} aria-label={t('pages.reader.title')} />
          </Tooltip>
          <Button type="text" icon={<HistoryOutlined />} onClick={() => setVersions(true)} aria-label={t('pages.versions.title')} />
          <Dropdown
            trigger={['click']}
            menu={{
              onClick: ({ key }) => void command(key),
              items: [
                { key: 'details', label: t('pages.commands.details') },
                { key: 'versions', label: t('pages.versions.title') },
                ...(page.rights.viewAnalytics ? [{ key: 'analytics', label: t('analytics.pageTitle') }] : []),
                { key: 'link', label: t('pages.commands.copyLink'), icon: <LinkOutlined /> },
                { key: 'email', label: t('pages.commands.email') },
                { key: 'qr', label: t('pages.commands.qr'), icon: <QrcodeOutlined /> },
                ...(page.rights.design && s.status === 'published' ? [{ key: 'addToNav', label: t('pages.commands.addToNavigation') }] : []),
                ...(page.rights.edit ? [{ key: 'copy', label: t('pages.commands.copy') }, { key: 'template', label: t('pages.commands.saveTemplate') }] : []),
                ...(page.rights.edit && !s.isHome ? [{ key: 'news', label: s.isNews ? t('pages.commands.removeNews') : t('pages.commands.promoteNews') }] : []),
                ...(page.rights.design && !s.isHome && s.status === 'published' && !s.isNews ? [{ key: 'home', label: t('pages.commands.setHome') }] : []),
                ...(page.rights.edit && !s.isHome && s.status === 'published' ? [{ key: 'unpublish', label: t('pages.commands.unpublish') }] : []),
                ...(page.rights.delete && !s.isHome ? [{ type: 'divider' as const }, { key: 'delete', label: t('common.delete'), danger: true }] : []),
              ],
            }}
          >
            <Button icon={<MoreOutlined />} aria-label={t('pages.commands.more')} />
          </Dropdown>
        </Space>
      </div>
      {page.approval && page.approval.status === 'pending' && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 12 }}
          title={t('pages.approval.pending', { step: page.approval.currentStep + 1, steps: page.approval.steps.length })}
          action={
            page.approval.canDecide && (
              <Space>
                <Button size="small" type="primary" onClick={() => ask(true)}>
                  {t('sites.requests.approve')}
                </Button>
                <Button size="small" danger onClick={() => ask(false)}>
                  {t('sites.requests.reject')}
                </Button>
              </Space>
            )
          }
        />
      )}
      {page.showsDraft && <Alert type="info" banner title={t('pages.draftBanner')} style={{ marginBottom: 12 }} />}
      <div ref={contentRef}>
        <PageRenderer site={site} page={page} content={page.content} title={s.title} />
      </div>
      {s.layout !== 'home' && !page.showsDraft && (
        <div className="bs-engagement">
          <Space wrap>
            <Button icon={page.likedByMe ? <LikeFilled /> : <LikeOutlined />} aria-pressed={page.likedByMe} onClick={() => like.mutate()} disabled={!page.rights.comment}>
              {t('pages.like')}
            </Button>
            <LikesCount page={page} />
            <span>
              <CommentOutlined /> {t('pages.commentsCount', { count: page.comments })}
            </span>
            <Button icon={page.savedForLater ? <BookFilled /> : <BookOutlined />} aria-pressed={page.savedForLater} onClick={() => saveLater.mutate()}>
              {page.savedForLater ? t('pages.saved.saved') : t('pages.saved.save')}
            </Button>
          </Space>
          <Comments page={page} />
        </div>
      )}
      <VersionsDrawer page={page} open={versions} onClose={() => setVersions(false)} />
      {page.rights.viewAnalytics && <PageAnalyticsDrawer pageId={page.summary.id} open={analytics} onClose={() => setAnalytics(false)} />}
      {reader && <ImmersiveReader title={page.summary.title} blocks={reader} onClose={() => setReader(null)} />}
      {qr && <PageQrModal url={`${window.location.origin}/sites/${site.alias}/pages/${page.summary.id}`} title={page.summary.title} onClose={() => setQr(false)} />}
      <DetailsDrawer page={page} open={details} onClose={() => setDetails(false)} />
    </div>
  )
}

function LikesCount({ page }: { page: Page }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const names = useQuery({ queryKey: ['pages', 'likes', page.summary.id, page.likes], queryFn: () => listPageLikes(page.summary.id), enabled: open })
  return (
    <>
      <Button type="link" onClick={() => setOpen(true)} disabled={page.likes === 0}>
        {t('pages.likes', { count: page.likes })}
      </Button>
      <Modal open={open} onCancel={() => setOpen(false)} footer={null} title={t('pages.likesTitle')}>
        <SimpleList dataSource={names.data ?? []} renderItem={(n) => <SimpleList.Item>{n}</SimpleList.Item>} loading={names.isLoading} />
      </Modal>
    </>
  )
}

function SiteSelect({ defaultValue, onChange }: { defaultValue: string; onChange: (v: string) => void }) {
  const { t } = useTranslation()
  const sites = useQuery({ queryKey: siteKeys.list('all'), queryFn: () => listSites('all') })
  return (
    <Select
      defaultValue={defaultValue}
      onChange={onChange}
      style={{ width: '100%' }}
      aria-label={t('pages.commands.targetSite')}
      options={(sites.data ?? []).map((s) => ({ value: s.id, label: s.title }))}
      showSearch
      optionFilterProp="label"
    />
  )
}

function UserSelect({ onChange }: { onChange: (v: string[]) => void }) {
  const { t } = useTranslation()
  const [options, setOptions] = useState<{ value: string; label: string }[]>([])
  return (
    <Select
      mode="multiple"
      style={{ width: '100%' }}
      placeholder={t('pages.commands.recipients')}
      filterOption={false}
      onSearch={(q) => void searchUsers(q).then((r) => setOptions(r.map((u) => ({ value: u.id, label: u.fullName }))))}
      onChange={onChange}
      options={options}
    />
  )
}

/** SharePoint's page QR code (SP-081): scan to open the page on a phone; downloadable as PNG for print. */
function PageQrModal({ url, title, onClose }: { url: string; title: string; onClose: () => void }) {
  const { t } = useTranslation()
  const download = () => {
    const canvas = document.querySelector<HTMLCanvasElement>('.bs-page-qr canvas')
    if (!canvas) return
    const a = document.createElement('a')
    a.href = canvas.toDataURL('image/png')
    a.download = `${title.replace(/[\\/:*?"<>|]+/g, '-').slice(0, 80) || 'page'}-qr.png`
    a.click()
  }
  return (
    <Modal open title={t('pages.commands.qrTitle', { title })} onCancel={onClose} footer={<Button onClick={download}>{t('pages.commands.qrDownload')}</Button>} destroyOnHidden>
      <div className="bs-page-qr" style={{ display: 'flex', justifyContent: 'center', padding: 8 }}>
        <QRCode value={url} size={220} type="canvas" bgColor="#ffffff" />
      </div>
      <Typography.Paragraph type="secondary" style={{ textAlign: 'center', overflowWrap: 'anywhere', marginBottom: 0 }}>{url}</Typography.Paragraph>
    </Modal>
  )
}
