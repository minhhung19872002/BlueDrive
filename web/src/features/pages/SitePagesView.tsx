import { useState } from 'react'
import { Button, Form, Input, Modal, Radio, Segmented, Select, Space, Switch, Table, Tag, Typography } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { createPage, listPages, pageKeys, restorePage, type PageLayout, type PageSummary } from '@/api/pages'
import type { Site } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'

type NewPage = { title: string; layout: PageLayout; templateId?: string; isNews?: boolean; privateDraft?: boolean }

/** "Trang của site" (S-201, S-207): pages, page templates, deleted pages; "Trang mới" from blank or a template. */
export default function SitePagesView({ site }: { site: Site }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [kind, setKind] = useState<'pages' | 'templates' | 'deleted'>('pages')
  const [query, setQuery] = useState('')
  const [creating, setCreating] = useState(false)
  const [form] = Form.useForm<NewPage>()
  const pages = useQuery({
    queryKey: pageKeys.list(site.id, kind, query),
    queryFn: () => listPages(site.id, { query: query || undefined, templates: kind === 'templates', deleted: kind === 'deleted' }),
  })
  const templates = useQuery({ queryKey: pageKeys.list(site.id, 'templates', ''), queryFn: () => listPages(site.id, { templates: true }), enabled: creating })
  const create = useApiMutation((v: NewPage) => createPage(site.id, v), {
    invalidate: [pageKeys.all],
    onSuccess: (p) => navigate(`/sites/${site.alias}/pages/${p.id}?edit=1`),
  })
  const restore = useApiMutation((id: string) => restorePage(id), { successMessage: t('pages.restored'), invalidate: [pageKeys.all] })

  return (
    <Space orientation="vertical" size={12} style={{ width: '100%' }}>
      <Space wrap style={{ justifyContent: 'space-between', width: '100%' }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          {t('pages.list.title')}
        </Typography.Title>
        <Space wrap>
          <Segmented
            value={kind}
            onChange={(v) => setKind(v as typeof kind)}
            options={[
              { value: 'pages', label: t('pages.list.pages') },
              { value: 'templates', label: t('pages.list.templates') },
              ...(site.rights.manage || site.rights.administer ? [{ value: 'deleted', label: t('pages.list.deleted') }] : []),
            ]}
          />
          <Input.Search allowClear placeholder={t('pages.list.search')} onSearch={setQuery} style={{ width: 220 }} />
          {site.rights.editPages && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
              {t('pages.list.new')}
            </Button>
          )}
        </Space>
      </Space>
      <Table<PageSummary>
        rowKey="id"
        loading={pages.isLoading}
        dataSource={pages.data ?? []}
        scroll={{ x: 720 }}
        columns={[
          {
            title: t('pages.editor.title'),
            dataIndex: 'title',
            render: (v: string, r) =>
              kind === 'deleted' ? v : (
                <Space>
                  <Link to={`/sites/${site.alias}/pages/${r.id}`}>{v}</Link>
                  {r.isHome && <Tag color="blue">{t('pages.home')}</Tag>}
                  {r.isNews && <Tag color="purple">{t('pages.news')}</Tag>}
                  {r.privateDraft && <Tag color="gold">{t('pages.list.privateDraft')}</Tag>}
                </Space>
              ),
          },
          { title: t('pages.list.status'), dataIndex: 'status', render: (v: string) => <Tag>{t(`pages.status.${v}`)}</Tag> },
          { title: t('pages.versions.version'), dataIndex: 'version' },
          { title: t('pages.list.editing'), dataIndex: 'editingBy' },
          { title: t('pages.properties.author'), dataIndex: 'authorName' },
          { title: t('pages.properties.modified'), dataIndex: 'modifiedAt', render: (v: string) => formatDateTime(v) },
          ...(kind === 'deleted'
            ? [{ key: 'restore', render: (_: unknown, r: PageSummary) => <Button size="small" onClick={() => restore.mutate(r.id)}>{t('pages.restore')}</Button> }]
            : []),
        ]}
      />
      <Modal open={creating} title={t('pages.list.new')} onCancel={() => setCreating(false)} onOk={() => form.submit()} confirmLoading={create.isPending} destroyOnHidden>
        <Form form={form} layout="vertical" initialValues={{ layout: 'article' }} onFinish={create.mutate}>
          <Form.Item name="title" label={t('pages.editor.title')} rules={[{ required: true, message: t('pages.list.titleRequired') }, { max: 255 }]}>
            <Input autoFocus />
          </Form.Item>
          <Form.Item name="templateId" label={t('pages.list.template')}>
            <Select allowClear placeholder={t('pages.list.blank')} options={(templates.data ?? []).map((p) => ({ value: p.id, label: p.title }))} />
          </Form.Item>
          <Form.Item name="layout" label={t('pages.list.layout')}>
            <Radio.Group options={(['article', 'home', 'blank', 'app'] as const).map((l) => ({ value: l, label: t(`pages.pageLayouts.${l}`) }))} />
          </Form.Item>
          <Form.Item name="isNews" valuePropName="checked" label={t('pages.list.asNews')}>
            <Switch />
          </Form.Item>
          <Form.Item name="privateDraft" valuePropName="checked" label={t('pages.list.privateDraft')} extra={t('pages.list.privateDraftHint')}>
            <Switch />
          </Form.Item>
        </Form>
      </Modal>
    </Space>
  )
}
