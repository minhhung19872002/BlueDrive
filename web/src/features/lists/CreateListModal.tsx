import { useState } from 'react'
import { Alert, Button, Card, Checkbox, Col, Form, Input, Modal, Radio, Row, Segmented, Select, Space, Table, Typography, Upload } from 'antd'
import { UploadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import {
  createList, createListFromFile, ensurePersonalSite, listKeys, listPersonalLists, listTemplates, PERSONAL_LISTS_KEY, previewImport, siteLists,
  type ColumnType, type ImportGuess, type ListTemplate,
} from '@/api/lists'
import type { Site } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import { COLUMN_TYPES } from './listDisplay'

type Source = 'blank' | 'template' | 'file' | 'list'

const FILE_TYPES: ColumnType[] = ['text', 'multiline_text', 'number', 'currency', 'date_time', 'boolean', 'choice', 'link']

/** "Danh sách mới" (spec 6.4.1): blank, a template, an Excel/CSV file (types guessed, previewed, chosen), or the structure of another list. Without a site: a personal list (SP-231). */
export default function CreateListModal({ site, onClose }: { site?: Site; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [source, setSource] = useState<Source>('blank')
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [nav, setNav] = useState(!!site)
  const place = async () => site ?? (await ensurePersonalSite(i18n.language))
  const [template, setTemplate] = useState<ListTemplate>('issues')
  const [copyFrom, setCopyFrom] = useState<string>()
  const [file, setFile] = useState<File | null>(null)
  const [guess, setGuess] = useState<(ImportGuess & { include: boolean; name: string })[]>([])
  const [titleHeader, setTitleHeader] = useState<string>()
  const [rowCount, setRowCount] = useState(0)
  const templates = useQuery({ queryKey: ['list-templates', i18n.language], queryFn: () => listTemplates(i18n.language), enabled: source === 'template' })
  const lists = useQuery<{ id: string; title: string }[]>({
    queryKey: site ? listKeys.site(site.id) : PERSONAL_LISTS_KEY,
    queryFn: () => (site ? siteLists(site.id) : listPersonalLists()),
    enabled: source === 'list',
  })
  const done = ({ alias, id }: { alias: string; id: string }) => {
    void qc.invalidateQueries({ queryKey: ['lists'] })
    void qc.invalidateQueries({ queryKey: ['sites'] })
    onClose()
    navigate(`/sites/${alias}/lists/${id}`)
  }
  const create = useApiMutation(async () => {
    const target = await place()
    if (source === 'file') {
      const r = await createListFromFile(target.id, file!, title.trim(), guess.filter((g) => g.include).map((g) => ({ header: g.header, name: g.name, type: g.type, isTitle: g.header === titleHeader })))
      if (r.errors.length > 0) Modal.warning({ title: t('lists.import.done', { count: r.imported }), content: <ul>{r.errors.slice(0, 20).map((e) => <li key={e.row}>{t('lists.import.row', { row: e.row })}: {e.message}</li>)}</ul> })
      return { alias: target.alias, id: r.listId }
    }
    const id = await createList(target.id, { title: title.trim(), description: description || undefined, template: source === 'template' ? template : 'custom', copyFromListId: source === 'list' ? copyFrom : undefined, showInNavigation: nav })
    return { alias: target.alias, id }
  }, { successMessage: t('lists.create.created'), onSuccess: done })
  const ready = title.trim().length > 0 && (source !== 'file' || (file && guess.some((g) => g.include))) && (source !== 'list' || !!copyFrom)
  return (
    <Modal open width={800} title={t('lists.create.title')} onCancel={onClose} onOk={() => create.mutate()} okText={t('lists.create.ok')} okButtonProps={{ disabled: !ready }} confirmLoading={create.isPending}>
      <Space orientation="vertical" style={{ width: '100%' }} size={12}>
        <Segmented<Source> block value={source} onChange={setSource}
          options={(['blank', 'template', 'file', 'list'] as Source[]).map((s) => ({ value: s, label: t(`lists.create.sources.${s}`) }))} />
        {source === 'template' && (
          <Row gutter={[12, 12]}>
            {(templates.data ?? []).filter((x) => x.template !== 'custom').map((x) => (
              <Col key={x.template} xs={24} sm={12} md={8}>
                <Card size="small" hoverable onClick={() => { setTemplate(x.template); if (!title) setTitle(x.name) }}
                  className={template === x.template ? 'bs-template-selected' : undefined} role="radio" aria-checked={template === x.template} tabIndex={0}
                  onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') setTemplate(x.template) }}>
                  <Card.Meta title={x.name} description={<><div>{x.description}</div><Typography.Text type="secondary" style={{ fontSize: 12 }}>{x.columns.join(' · ')}</Typography.Text></>} />
                </Card>
              </Col>
            ))}
          </Row>
        )}
        {source === 'file' && (
          <Space orientation="vertical" style={{ width: '100%' }}>
            <Upload accept=".xlsx,.csv" maxCount={1} beforeUpload={async (f) => {
              setFile(f)
              const p = await previewImport(f, undefined, (await place()).id)
              setGuess(p.columns.map((c) => ({ ...c, include: true, name: c.header })))
              setTitleHeader(p.columns.find((c) => c.type === 'text')?.header ?? p.columns[0]?.header)
              setRowCount(p.rowCount)
              if (!title) setTitle(f.name.replace(/\.[^.]+$/, ''))
              return false
            }}>
              <Button icon={<UploadOutlined />}>{t('lists.import.choose')}</Button>
            </Upload>
            {guess.length > 0 && (
              <>
                <Alert type="info" showIcon title={t('lists.create.preview', { count: rowCount })} />
                <Table
                  rowKey="header"
                  size="small"
                  pagination={false}
                  scroll={{ x: 640, y: 320 }}
                  dataSource={guess}
                  columns={[
                    { title: t('lists.create.include'), width: 70, render: (_, g, i) => <Checkbox checked={g.include} onChange={(e) => setGuess(guess.map((x, j) => (j === i ? { ...x, include: e.target.checked } : x)))} aria-label={g.header} /> },
                    { title: t('lists.create.titleColumn'), width: 80, render: (_, g) => <Radio checked={titleHeader === g.header} onChange={() => setTitleHeader(g.header)} aria-label={t('lists.create.titleColumn')} /> },
                    { title: t('lists.columns.name'), render: (_, g, i) => <Input size="small" value={g.name} onChange={(e) => setGuess(guess.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)))} aria-label={g.header} /> },
                    { title: t('lists.columns.type'), width: 170, render: (_, g, i) => (
                      <Select size="small" style={{ width: '100%' }} value={g.type} onChange={(type: ColumnType) => setGuess(guess.map((x, j) => (j === i ? { ...x, type } : x)))}
                        options={COLUMN_TYPES.filter((x) => FILE_TYPES.includes(x)).map((x) => ({ value: x, label: t(`lists.types.${x}`) }))} disabled={g.header === titleHeader} />
                    ) },
                    { title: t('lists.create.samples'), render: (_, g) => <Typography.Text type="secondary" ellipsis>{g.samples.join(' · ')}</Typography.Text> },
                  ]}
                />
              </>
            )}
          </Space>
        )}
        {source === 'list' && (
          <Form.Item label={t('lists.create.copyFrom')} required style={{ marginBottom: 0 }}>
            <Select value={copyFrom} onChange={setCopyFrom} options={(lists.data ?? []).map((l) => ({ value: l.id, label: l.title }))} />
          </Form.Item>
        )}
        <Form layout="vertical">
          <Form.Item label={t('lists.settings.name')} required><Input value={title} maxLength={255} onChange={(e) => setTitle(e.target.value)} /></Form.Item>
          {source !== 'file' && <Form.Item label={t('lists.settings.description')}><Input.TextArea rows={2} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} /></Form.Item>}
          {site && source !== 'file' && <Checkbox checked={nav} onChange={(e) => setNav(e.target.checked)}>{t('lists.settings.navigation')}</Checkbox>}
        </Form>
      </Space>
    </Modal>
  )
}
