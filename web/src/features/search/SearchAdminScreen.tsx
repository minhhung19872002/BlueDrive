import { useState } from 'react'
import { Button, Card, DatePicker, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs, { type Dayjs } from 'dayjs'
import {
  deleteBookmark,
  deleteVertical,
  reindexSearch,
  saveBookmark,
  saveVertical,
  searchBookmarks,
  searchVerticals,
  type SearchBookmark,
  type SearchKind,
} from '@/api/unifiedSearch'
import PageHeader from '@/components/PageHeader'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import { useApiMutation } from '@/hooks/useApiMutation'

const KINDS: SearchKind[] = ['page', 'news', 'list_item', 'file', 'image', 'site', 'person']

function BookmarkEditor({ bookmark, onClose }: { bookmark: SearchBookmark | null; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [title, setTitle] = useState(bookmark?.title ?? '')
  const [url, setUrl] = useState(bookmark?.url ?? 'https://')
  const [description, setDescription] = useState(bookmark?.description ?? '')
  const [keywords, setKeywords] = useState<string[]>(bookmark?.keywords ?? [])
  // Existing audiences are kept by id; the picker adds groups.
  const [audiences, setAudiences] = useState<PrincipalValue[]>([])
  const [range, setRange] = useState<[Dayjs | null, Dayjs | null]>([
    bookmark?.validFrom ? dayjs(bookmark.validFrom) : null,
    bookmark?.validTo ? dayjs(bookmark.validTo) : null,
  ])
  const save = useApiMutation(
    () =>
      saveBookmark({
        id: bookmark?.id,
        title,
        url,
        description,
        keywords,
        audiences: [...(bookmark?.audiences ?? []), ...audiences.map((a) => splitPrincipal(a.value).id)],
        validFrom: range[0]?.toISOString() ?? null,
        validTo: range[1]?.toISOString() ?? null,
      }),
    {
      successMessage: t('siteSearch.admin.saved'),
      onSuccess: () => {
        void qc.invalidateQueries({ queryKey: ['search-bookmarks'] })
        onClose()
      },
    },
  )
  return (
    <Modal
      open
      title={bookmark ? t('siteSearch.admin.editBookmark') : t('siteSearch.admin.addBookmark')}
      onCancel={onClose}
      onOk={() => save.mutate()}
      okButtonProps={{ loading: save.isPending, disabled: !title.trim() || keywords.length === 0 }}
    >
      <Form layout="vertical">
        <Form.Item label={t('siteSearch.admin.bookmarkTitle')} required>
          <Input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={255} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.url')} required>
          <Input value={url} onChange={(e) => setUrl(e.target.value)} maxLength={2000} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.description')}>
          <Input.TextArea value={description} onChange={(e) => setDescription(e.target.value)} maxLength={1000} rows={2} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.keywords')} required extra={t('siteSearch.admin.keywordsHint')}>
          <Select mode="tags" value={keywords} onChange={setKeywords} open={false} tokenSeparators={[',', ';']} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.validity')}>
          <DatePicker.RangePicker allowEmpty={[true, true]} value={range} onChange={(r) => setRange([r?.[0] ?? null, r?.[1] ?? null])} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.audiences')} extra={t('siteSearch.admin.audiencesHint', { count: bookmark?.audiences.length ?? 0 })}>
          <PrincipalSelect multiple types={['group', 'organization', 'role', 'user']} value={audiences} onChange={setAudiences} />
        </Form.Item>
      </Form>
    </Modal>
  )
}

function VerticalEditor({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [kinds, setKinds] = useState<SearchKind[]>(['page', 'news'])
  const [template, setTemplate] = useState('')
  const save = useApiMutation(() => saveVertical({ name, kinds, queryTemplate: template }), {
    successMessage: t('siteSearch.admin.saved'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['search-verticals'] })
      onClose()
    },
  })
  return (
    <Modal open title={t('siteSearch.admin.addVertical')} onCancel={onClose} onOk={() => save.mutate()} okButtonProps={{ loading: save.isPending, disabled: !name.trim() || kinds.length === 0 }}>
      <Form layout="vertical">
        <Form.Item label={t('siteSearch.admin.verticalName')} required>
          <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={100} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.kinds')} required>
          <Select mode="multiple" value={kinds} onChange={setKinds} options={KINDS.map((k) => ({ value: k, label: t(`siteSearch.kinds.${k}`) }))} />
        </Form.Item>
        <Form.Item label={t('siteSearch.admin.queryTemplate')} extra={t('siteSearch.admin.queryTemplateHint')}>
          <Input value={template} onChange={(e) => setTemplate(e.target.value)} maxLength={200} />
        </Form.Item>
      </Form>
    </Modal>
  )
}

/** Organisation search settings (spec 6.8): bookmarks, custom verticals, index rebuild. */
export default function SearchAdminScreen() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const bookmarks = useQuery({ queryKey: ['search-bookmarks'], queryFn: searchBookmarks })
  const verticals = useQuery({ queryKey: ['search-verticals'], queryFn: () => searchVerticals() })
  const [editing, setEditing] = useState<SearchBookmark | null | undefined>(undefined)
  const [addingVertical, setAddingVertical] = useState(false)
  const remove = useApiMutation((id: string) => deleteBookmark(id), {
    successMessage: t('siteSearch.admin.deleted'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['search-bookmarks'] }),
  })
  const removeVertical = useApiMutation((id: string) => deleteVertical(id), {
    successMessage: t('siteSearch.admin.deleted'),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['search-verticals'] }),
  })
  const reindex = useApiMutation(() => reindexSearch(), { successMessage: (r) => t('siteSearch.admin.reindexed', { count: r.indexed }) })
  const now = dayjs()
  return (
    <>
      <PageHeader
        title={t('siteSearch.admin.title')}
        extra={
          <Button loading={reindex.isPending} onClick={() => reindex.mutate()}>
            {t('siteSearch.admin.reindex')}
          </Button>
        }
      />
      <Space orientation="vertical" style={{ width: '100%' }} size="large">
        <Card
          title={t('siteSearch.admin.bookmarks')}
          extra={
            <Button icon={<PlusOutlined />} onClick={() => setEditing(null)}>
              {t('siteSearch.admin.addBookmark')}
            </Button>
          }
        >
          <Table
            rowKey="id"
            loading={bookmarks.isLoading}
            dataSource={bookmarks.data ?? []}
            pagination={false}
            scroll={{ x: 'max-content' }}
            columns={[
              { title: t('siteSearch.admin.bookmarkTitle'), dataIndex: 'title', render: (v: string, b) => <Button type="link" style={{ padding: 0 }} onClick={() => setEditing(b)}>{v}</Button> },
              { title: t('siteSearch.admin.keywords'), dataIndex: 'keywords', render: (k: string[]) => k.map((x) => <Tag key={x}>{x}</Tag>) },
              {
                title: t('siteSearch.admin.status'),
                render: (_, b) =>
                  b.validTo && dayjs(b.validTo).isBefore(now) ? (
                    <Tag>{t('siteSearch.admin.expired')}</Tag>
                  ) : b.validFrom && dayjs(b.validFrom).isAfter(now) ? (
                    <Tag color="blue">{t('siteSearch.admin.scheduled')}</Tag>
                  ) : (
                    <Tag color="green">{t('siteSearch.admin.active')}</Tag>
                  ),
              },
              {
                title: '',
                width: 60,
                render: (_, b) => (
                  <Popconfirm title={t('siteSearch.admin.deleteConfirm')} onConfirm={() => remove.mutate(b.id)}>
                    <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} />
                  </Popconfirm>
                ),
              },
            ]}
          />
        </Card>
        <Card
          title={t('siteSearch.admin.verticals')}
          extra={
            <Button icon={<PlusOutlined />} onClick={() => setAddingVertical(true)}>
              {t('siteSearch.admin.addVertical')}
            </Button>
          }
        >
          <Table
            rowKey="key"
            loading={verticals.isLoading}
            dataSource={verticals.data ?? []}
            pagination={false}
            scroll={{ x: 'max-content' }}
            columns={[
              { title: t('siteSearch.admin.verticalName'), render: (_, v) => (v.builtIn ? t(`siteSearch.verticals.${v.key}`) : v.name) },
              { title: t('siteSearch.admin.kinds'), dataIndex: 'kinds', render: (k: SearchKind[]) => k.map((x) => <Tag key={x}>{t(`siteSearch.kinds.${x}`)}</Tag>) },
              { title: t('siteSearch.admin.queryTemplate'), dataIndex: 'queryTemplate' },
              {
                title: '',
                width: 60,
                render: (_, v) =>
                  !v.builtIn &&
                  v.id && (
                    <Popconfirm title={t('siteSearch.admin.deleteConfirm')} onConfirm={() => removeVertical.mutate(v.id!)}>
                      <Button type="text" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} />
                    </Popconfirm>
                  ),
              },
            ]}
          />
        </Card>
      </Space>
      {editing !== undefined && <BookmarkEditor bookmark={editing} onClose={() => setEditing(undefined)} />}
      {addingVertical && <VerticalEditor onClose={() => setAddingVertical(false)} />}
    </>
  )
}
