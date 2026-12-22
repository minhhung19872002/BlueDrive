import { useState } from 'react'
import { App, Button, Card, Checkbox, Col, Empty, Form, Input, InputNumber, Modal, Popconfirm, Row, Select, Space, Spin, Tag, Tree, Typography } from 'antd'
import { DeleteOutlined, DownloadOutlined, PlusOutlined, SettingOutlined, UploadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { DataNode } from 'antd/es/tree'
import { deleteTerm, ensureSiteTermGroup, getTermSet, importTermSet, reuseTerm, saveTerm, saveTermGroup, saveTermSet, searchTerms, termLabel, termStore, type Term, type TermGroup } from '@/api/taxonomy'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import { useApiMutation } from '@/hooks/useApiMutation'

function TermEditor({ setId, term, parentId, terms, onClose }: { setId: string; term: Term | null; parentId: string | null; terms: Term[]; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [name, setName] = useState(term?.name ?? '')
  const [en, setEn] = useState(term?.labels?.en ?? '')
  const [vi, setVi] = useState(term?.labels?.vi ?? '')
  const [synonyms, setSynonyms] = useState<string[]>(term?.synonyms ?? [])
  const [parent, setParent] = useState<string | null>(term?.parentId ?? parentId)
  const [order, setOrder] = useState(term?.sortOrder ?? 0)
  const [deprecated, setDeprecated] = useState(term?.isDeprecated ?? false)
  const [url, setUrl] = useState(term?.navigationUrl ?? '')
  const save = useApiMutation(() => saveTerm(setId, { parentId: parent, name, labels: { ...(en ? { en } : {}), ...(vi ? { vi } : {}) }, synonyms, sortOrder: order, isDeprecated: deprecated, navigationUrl: url.trim() || null }, term?.id), {
    successMessage: t('taxonomy.saved'),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['term-sets', setId] })
      onClose()
    },
  })
  const reused = !!term?.sourceTermId
  return (
    <Modal open title={term ? t('taxonomy.editTerm') : t('taxonomy.addTerm')} onCancel={onClose} onOk={() => save.mutate()} okButtonProps={{ disabled: !name.trim() }} confirmLoading={save.isPending}>
      <Form layout="vertical">
        <Form.Item label={t('taxonomy.name')} required extra={reused ? t('taxonomy.reusedHint') : undefined}><Input value={name} disabled={reused} maxLength={255} onChange={(e) => setName(e.target.value)} autoFocus /></Form.Item>
        <Row gutter={12}>
          <Col span={12}><Form.Item label="English"><Input value={en} disabled={reused} maxLength={255} onChange={(e) => setEn(e.target.value)} /></Form.Item></Col>
          <Col span={12}><Form.Item label="Tiếng Việt"><Input value={vi} disabled={reused} maxLength={255} onChange={(e) => setVi(e.target.value)} /></Form.Item></Col>
        </Row>
        <Form.Item label={t('taxonomy.synonyms')}><Select mode="tags" value={synonyms} onChange={setSynonyms} /></Form.Item>
        <Form.Item label={t('taxonomy.parent')}>
          <Select allowClear value={parent ?? undefined} onChange={(v) => setParent(v ?? null)} options={terms.filter((x) => x.id !== term?.id).map((x) => ({ value: x.id, label: x.name }))} />
        </Form.Item>
        <Form.Item label={t('taxonomy.navigationUrl')} extra={t('taxonomy.navigationUrlHint')}><Input value={url} maxLength={2000} onChange={(e) => setUrl(e.target.value)} /></Form.Item>
        <Space>
          <Form.Item label={t('taxonomy.order')}><InputNumber value={order} onChange={(v) => setOrder(v ?? 0)} /></Form.Item>
          <Checkbox checked={deprecated} onChange={(e) => setDeprecated(e.target.checked)}>{t('taxonomy.deprecated')}</Checkbox>
        </Space>
      </Form>
    </Modal>
  )
}

function ReuseModal({ setId, groups, onClose }: { setId: string; groups: { id: string; name: string }[]; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const [from, setFrom] = useState<string>()
  const [q, setQ] = useState('')
  const [term, setTerm] = useState<string>()
  const found = useQuery({ queryKey: ['term-search', from, q], queryFn: () => searchTerms(from!, q, i18n.language), enabled: !!from })
  const reuse = useApiMutation(() => reuseTerm(setId, term!), { successMessage: t('taxonomy.saved'), onSuccess: () => { void qc.invalidateQueries({ queryKey: ['term-sets', setId] }); onClose() } })
  return (
    <Modal open title={t('taxonomy.reuse')} onCancel={onClose} onOk={() => reuse.mutate()} okButtonProps={{ disabled: !term }} confirmLoading={reuse.isPending}>
      <Space orientation="vertical" style={{ width: '100%' }}>
        <Select style={{ width: '100%' }} placeholder={t('taxonomy.fromSet')} value={from} onChange={setFrom} options={groups.filter((g) => g.id !== setId).map((g) => ({ value: g.id, label: g.name }))} />
        <Select style={{ width: '100%' }} showSearch filterOption={false} onSearch={setQ} placeholder={t('taxonomy.searchTerm')} value={term} onChange={setTerm}
          options={(found.data ?? []).map((m) => ({ value: m.id, label: m.path }))} />
      </Space>
    </Modal>
  )
}

function SetPanel({ setId, allSets }: { setId: string; allSets: { id: string; name: string }[] }) {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const set = useQuery({ queryKey: ['term-sets', setId], queryFn: () => getTermSet(setId) })
  const [editing, setEditing] = useState<{ term: Term | null; parentId: string | null } | null>(null)
  const [reusing, setReusing] = useState(false)
  const remove = useApiMutation((id: string) => deleteTerm(id), { onSuccess: () => void qc.invalidateQueries({ queryKey: ['term-sets', setId] }) })
  if (!set.data) return <Spin />
  const terms = set.data.terms
  const tree = (parent: string | null): DataNode[] =>
    terms.filter((x) => (x.parentId ?? null) === parent).map((x) => ({
      key: x.id,
      title: (
        <Space size={4}>
          <span>{termLabel(x, i18n.language)}</span>
          {x.isDeprecated && <Tag>{t('taxonomy.deprecated')}</Tag>}
          {x.sourceTermId && <Tag color="blue">{t('taxonomy.reused')}</Tag>}
          {x.synonyms.length > 0 && <Typography.Text type="secondary">({x.synonyms.join(', ')})</Typography.Text>}
          {set.data!.canManage && (
            <>
              <Button size="small" type="link" onClick={(e) => { e.stopPropagation(); setEditing({ term: x, parentId: x.parentId ?? null }) }}>{t('common.edit')}</Button>
              <Button size="small" type="link" icon={<PlusOutlined />} aria-label={t('taxonomy.addChild')} onClick={(e) => { e.stopPropagation(); setEditing({ term: null, parentId: x.id }) }} />
              <Popconfirm title={t('taxonomy.deleteConfirm')} onConfirm={() => remove.mutate(x.id)}><Button size="small" type="link" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} /></Popconfirm>
            </>
          )}
        </Space>
      ),
      children: tree(x.id),
    }))
  return (
    <Card size="small" title={set.data.set.name} extra={set.data.canManage && (
      <Space>
        <Button size="small" icon={<PlusOutlined />} onClick={() => setEditing({ term: null, parentId: null })}>{t('taxonomy.addTerm')}</Button>
        <Button size="small" onClick={() => setReusing(true)}>{t('taxonomy.reuse')}</Button>
      </Space>
    )}>
      {terms.length === 0 ? <Empty description={t('taxonomy.noTerms')} /> : <Tree blockNode defaultExpandAll selectable={false} treeData={tree(null)} />}
      {editing && <TermEditor setId={setId} term={editing.term} parentId={editing.parentId} terms={terms} onClose={() => setEditing(null)} />}
      {reusing && <ReuseModal setId={setId} groups={allSets} onClose={() => setReusing(false)} />}
    </Card>
  )
}

/** The term store (spec 6.6): groups (site administrators), term sets and terms (the group's managers). */
/** SharePoint's sample import file: the set on the first row, each row a term with its upper levels. */
const SAMPLE_CSV = [
  '"Term Set Name","Term Set Description","LCID","Available for Tagging","Term Description","Level 1 Term","Level 2 Term","Level 3 Term"',
  '"Departments","Organisation units",,TRUE,,"Operations","Logistics",',
  ',,,TRUE,,"Operations","Facilities","Buildings"',
  ',,,TRUE,,"Finance",,',
].join('\r\n')

/** SP-238: imports a term set from a CSV in SharePoint's layout. */
function ImportSetModal({ groupId, onClose, onImported }: { groupId: string; onClose: () => void; onImported: (setId: string) => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const run = useApiMutation((csv: string) => importTermSet(groupId, csv), {
    onSuccess: (r) => {
      message.success(t('taxonomy.import.done', { name: r.name, count: r.terms }))
      onImported(r.setId)
    },
  })
  const downloadSample = () => {
    const url = URL.createObjectURL(new Blob(['\uFEFF' + SAMPLE_CSV], { type: 'text/csv;charset=utf-8' }))
    const a = document.createElement('a')
    a.href = url
    a.download = 'term-set-sample.csv'
    a.click()
    URL.revokeObjectURL(url)
  }
  return (
    <Modal open title={t('taxonomy.import.title')} onCancel={onClose} footer={null} destroyOnHidden>
      <Space orientation="vertical" style={{ width: '100%' }}>
        <Typography.Paragraph type="secondary">{t('taxonomy.import.hint')}</Typography.Paragraph>
        <Space wrap>
          <Button icon={<DownloadOutlined />} onClick={downloadSample}>{t('taxonomy.import.sample')}</Button>
          <Button type="primary" icon={<UploadOutlined />} loading={run.isPending} onClick={() => {
            const input = document.createElement('input')
            input.type = 'file'
            input.accept = '.csv,text/csv'
            input.onchange = () => {
              const file = input.files?.[0]
              if (file) void file.text().then((csv) => run.mutate(csv))
            }
            input.click()
          }}>{t('taxonomy.import.choose')}</Button>
        </Space>
      </Space>
    </Modal>
  )
}

/** SP-240: the group's name and description, its managers (site administrators choose them) and contributors (managers choose them). */
function GroupEditor({ group, onClose }: { group: TermGroup; onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const pick = (ids: string[]) =>
    ids.map((id) => group.people.find((p) => p.id === id)).filter((p) => p !== undefined).map((p) => ({ value: `${p.kind}:${p.id}`, label: p.name }))
  const [name, setName] = useState(group.name)
  const [description, setDescription] = useState(group.description ?? '')
  const [managers, setManagers] = useState<PrincipalValue[]>(() => pick(group.managerIds))
  const [contributors, setContributors] = useState<PrincipalValue[]>(() => pick(group.contributorIds))
  const ids = (list: PrincipalValue[]) => list.map((m) => splitPrincipal(m.value).id)
  const save = useApiMutation(
    () =>
      saveTermGroup(
        { name, description: description.trim() || null, managerIds: group.canEditManagers ? ids(managers) : undefined, contributorIds: ids(contributors) },
        group.id,
      ),
    {
      successMessage: t('taxonomy.saved'),
      onSuccess: () => {
        void qc.invalidateQueries({ queryKey: ['term-store'] })
        onClose()
      },
    },
  )
  return (
    <Modal open title={t('taxonomy.editGroup')} onCancel={onClose} onOk={() => save.mutate()} okButtonProps={{ disabled: !name.trim(), loading: save.isPending }}>
      <Form layout="vertical">
        <Form.Item label={t('taxonomy.name')} required>
          <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={255} />
        </Form.Item>
        <Form.Item label={t('taxonomy.groupDescription')}>
          <Input.TextArea value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} autoSize={{ minRows: 2, maxRows: 5 }} />
        </Form.Item>
        <Form.Item label={t('taxonomy.managers')} extra={group.canEditManagers ? undefined : t('taxonomy.managersHint')}>
          {group.canEditManagers ? (
            <PrincipalSelect multiple types={['user', 'group']} value={managers} onChange={setManagers} />
          ) : (
            <Space size={[4, 4]} wrap>
              {managers.map((m) => (
                <Tag key={m.value}>{m.label}</Tag>
              ))}
            </Space>
          )}
        </Form.Item>
        <Form.Item label={t('taxonomy.contributors')} extra={t('taxonomy.contributorsHint')}>
          <PrincipalSelect multiple types={['user', 'group']} value={contributors} onChange={setContributors} />
        </Form.Item>
      </Form>
    </Modal>
  )
}

/**
 * The term store (S-603). With a site (its settings, SP-239): only the site's own term group, which its owners make on first use;
 * the organisation's sets stay available to reuse terms from.
 */
export default function TermStoreScreen({ siteId, canCreate = false }: { siteId?: string; canCreate?: boolean } = {}) {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const qc = useQueryClient()
  const store = useQuery({ queryKey: ['term-store', siteId], queryFn: () => termStore(siteId) })
  const shown = (store.data ?? []).filter((g) => !siteId || g.siteId === siteId)
  const ensure = useApiMutation(() => ensureSiteTermGroup(siteId!), { invalidate: [['term-store'], ['catalogs']] })
  const [setId, setSetId] = useState<string>()
  const [groupName, setGroupName] = useState('')
  const [managers, setManagers] = useState<PrincipalValue[]>([])
  const [importing, setImporting] = useState<string | null>(null)
  const [editing, setEditing] = useState<TermGroup | null>(null)
  const addGroup = useApiMutation(() => saveTermGroup({ name: groupName, managerIds: managers.map((m) => splitPrincipal(m.value).id) }), {
    successMessage: t('taxonomy.saved'),
    onSuccess: () => { setGroupName(''); setManagers([]); void qc.invalidateQueries({ queryKey: ['term-store'] }) },
  })
  const addSet = (groupId: string) => {
    let name = ''
    modal.confirm({
      title: t('taxonomy.addSet'),
      content: <Input autoFocus onChange={(e) => (name = e.target.value)} aria-label={t('taxonomy.name')} />,
      onOk: async () => {
        const id = await saveTermSet({ groupId, name })
        await qc.invalidateQueries({ queryKey: ['term-store'] })
        setSetId(id)
      },
    })
  }
  const allSets = (store.data ?? []).flatMap((g) => g.sets.map((s) => ({ id: s.id, name: `${g.name} › ${s.name}` })))
  return (
    <Space orientation="vertical" size={16} style={{ width: '100%' }}>
      {siteId ? (
        <Typography.Text type="secondary">{t('taxonomy.siteGroupHint')}</Typography.Text>
      ) : (
        <Typography.Title level={3} style={{ margin: 0 }}>{t('taxonomy.title')}</Typography.Title>
      )}
      <Row gutter={16}>
        <Col xs={24} md={9}>
          <Space orientation="vertical" style={{ width: '100%' }}>
            {siteId && store.data && shown.length === 0 && (
              <Empty description={t('taxonomy.noSiteGroup')}>
                {canCreate && (
                  <Button type="primary" icon={<PlusOutlined />} loading={ensure.isPending} onClick={() => ensure.mutate()}>
                    {t('taxonomy.createSiteGroup')}
                  </Button>
                )}
              </Empty>
            )}
            {shown.map((g) => (
              <Card key={g.id} size="small" title={g.name} extra={(g.canManage || g.canEditGroup) && (
                <Space size={4}>
                  {g.canEditGroup && (
                    <Button size="small" icon={<SettingOutlined />} aria-label={t('taxonomy.editGroup')} title={t('taxonomy.editGroup')} onClick={() => setEditing(g)} />
                  )}
                  <Button size="small" icon={<PlusOutlined />} onClick={() => addSet(g.id)}>{t('taxonomy.addSet')}</Button>
                  <Button size="small" icon={<UploadOutlined />} aria-label={t('taxonomy.import.button')} title={t('taxonomy.import.button')} onClick={() => setImporting(g.id)} />
                </Space>
              )}>
                {g.sets.length === 0 ? <Typography.Text type="secondary">{t('taxonomy.noSets')}</Typography.Text> : g.sets.map((s) => (
                  <Button key={s.id} type={s.id === setId ? 'primary' : 'text'} block className="bs-term-set-button" title={s.name} onClick={() => setSetId(s.id)}><span>{s.name} ({s.termCount})</span></Button>
                ))}
              </Card>
            ))}
            {!siteId && <Card size="small" title={t('taxonomy.addGroup')}>
              <Space orientation="vertical" style={{ width: '100%' }}>
                <Input placeholder={t('taxonomy.name')} value={groupName} onChange={(e) => setGroupName(e.target.value)} />
                <PrincipalSelect multiple types={['user', 'group']} value={managers} onChange={setManagers} placeholder={t('taxonomy.managers')} />
                <Button type="primary" disabled={!groupName.trim()} loading={addGroup.isPending} onClick={() => addGroup.mutate()}>{t('taxonomy.addGroup')}</Button>
                <Typography.Text type="secondary">{t('taxonomy.groupHint')}</Typography.Text>
              </Space>
            </Card>}
          </Space>
        </Col>
        <Col xs={24} md={15}>{setId ? <SetPanel key={setId} setId={setId} allSets={allSets} /> : <Empty description={t('taxonomy.chooseSet')} />}</Col>
      </Row>
      {editing && <GroupEditor key={editing.id} group={editing} onClose={() => setEditing(null)} />}
      {importing && (
        <ImportSetModal groupId={importing} onClose={() => setImporting(null)} onImported={(id) => {
          setImporting(null)
          void qc.invalidateQueries({ queryKey: ['term-store'] })
          setSetId(id)
        }} />
      )}
    </Space>
  )
}
