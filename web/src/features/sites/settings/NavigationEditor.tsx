import { useMemo, useState, type ReactNode } from 'react'
import { Button, Card, Col, Empty, Form, Input, Row, Segmented, Select, Space, Switch, Tree, Typography, type TreeProps } from 'antd'
import { AddonInput } from '@/components/WithAddon'
import { ArrowDownOutlined, ArrowUpOutlined, DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getSiteContents, getSiteNavigation, saveSiteNavigation, setNavigationSource, siteKeys, type NavigationArea, type NavigationNode, type NavigationNodeInput, type Site } from '@/api/sites'
import { listUserGroups } from '@/api/users'
import { listPages } from '@/api/pages'
import { termStore } from '@/api/taxonomy'
import { useApiMutation } from '@/hooks/useApiMutation'

interface EditNode extends NavigationNodeInput {
  key: string
  children: EditNode[]
}

let seq = 0
const newKey = () => `n${++seq}`

function fromServer(nodes: NavigationNode[]): EditNode[] {
  return nodes.map((n) => ({
    key: newKey(),
    title: n.title,
    titleTranslations: n.titleTranslations ?? {},
    url: n.url,
    targetKind: n.targetKind,
    targetId: n.targetId,
    openInNewTab: n.openInNewTab,
    audiences: n.audiences,
    children: fromServer(n.children),
  }))
}

function toInput(nodes: EditNode[]): NavigationNodeInput[] {
  return nodes.map((n) => ({
    title: n.title,
    titleTranslations: n.titleTranslations,
    url: n.url,
    targetKind: n.targetKind,
    targetId: n.targetId,
    openInNewTab: n.openInNewTab,
    audiences: n.audiences,
    children: toInput(n.children),
  }))
}

function depthOf(nodes: EditNode[]): number {
  return nodes.length === 0 ? 0 : 1 + Math.max(...nodes.map((n) => depthOf(n.children)))
}

function find(nodes: EditNode[], key: string): { list: EditNode[]; index: number; node: EditNode; depth: number } | null {
  const walk = (list: EditNode[], depth: number): ReturnType<typeof find> => {
    for (let i = 0; i < list.length; i++) {
      if (list[i]!.key === key) return { list, index: i, node: list[i]!, depth }
      const inner = walk(list[i]!.children, depth + 1)
      if (inner) return inner
    }
    return null
  }
  return walk(nodes, 1)
}

/** Navigation editor (S-704): links of up to 3 levels (footer: 1 or 2), reordered by drag or buttons, translated titles, audiences. */
/** Navigation of a site, its footer, its hub — or, with load/save, the organisation's global navigation (stored on the home site). */
export default function NavigationEditor({ site, area, load, save }: { site: Site; area: NavigationArea; load?: () => Promise<NavigationNode[]>; save?: (nodes: NavigationNodeInput[]) => Promise<number> }) {
  const loaded = useQuery({ queryKey: siteKeys.navigation(site.id, area), queryFn: load ?? (() => getSiteNavigation(site.id, area)) })
  if (!loaded.data) return null
  const editor = <Editor key={loaded.dataUpdatedAt} site={site} area={area} initial={loaded.data} saver={save} />
  return area === 'site' ? <NavigationSource site={site}>{editor}</NavigationSource> : editor
}

/** SP-284: the site's links are edited here, or are the terms of a term set (SharePoint's managed navigation). */
function NavigationSource({ site, children }: { site: Site; children: ReactNode }) {
  const { t } = useTranslation()
  const [terms, setTerms] = useState(!!site.navigationTermSetId)
  const store = useQuery({ queryKey: ['term-store', site.id], queryFn: () => termStore(site.id), enabled: terms })
  const source = useApiMutation((id: string | null) => setNavigationSource(site.id, id), { successMessage: t('sites.settings.saved'), invalidate: [siteKeys.all] })
  return (
    <>
      <Form layout="vertical" disabled={!site.rights.design || source.isPending}>
        <Form.Item label={t('sites.nav.source')}>
          <Segmented
            disabled={!site.rights.design || source.isPending}
            value={terms ? 'terms' : 'links'}
            options={(['links', 'terms'] as const).map((k) => ({ value: k, label: t(`sites.nav.sources.${k}`) }))}
            onChange={(v) => {
              setTerms(v === 'terms')
              if (v === 'links' && site.navigationTermSetId) source.mutate(null)
            }}
          />
        </Form.Item>
        {terms && (
          <Form.Item label={t('sites.nav.termSet')} extra={t('sites.nav.termSetHint')}>
            <Select
              aria-label={t('sites.nav.termSet')}
              showSearch={{ optionFilterProp: 'label' }}
              loading={store.isLoading}
              value={site.navigationTermSetId ?? undefined}
              onChange={(v: string) => source.mutate(v)}
              options={(store.data ?? []).filter((g) => g.sets.length > 0).map((g) => ({ label: g.name, options: g.sets.map((s) => ({ value: s.id, label: s.name })) }))}
            />
          </Form.Item>
        )}
      </Form>
      {!terms && children}
    </>
  )
}

function Editor({ site, area, initial, saver }: { site: Site; area: NavigationArea; initial: NavigationNode[]; saver?: (nodes: NavigationNodeInput[]) => Promise<number> }) {
  const { t } = useTranslation()
  const maxDepth = area === 'footer' ? (site.footer.layout === 'extended' ? 2 : 1) : 3
  const contents = useQuery({ queryKey: siteKeys.contents(site.id), queryFn: () => getSiteContents(site.id) })
  const pages = useQuery({ queryKey: ['pages', 'list', site.id, 'nav', ''], queryFn: () => listPages(site.id) })
  const groups = useQuery({ queryKey: ['user-groups', 'nav-audiences'], queryFn: () => listUserGroups({ page: 1, pageSize: 200 }) })
  const [tree, setTree] = useState<EditNode[]>(() => fromServer(initial))
  const [selected, setSelected] = useState<string>()
  const [dirty, setDirty] = useState(false)

  const save = useApiMutation(() => (saver ? saver(toInput(tree)) : saveSiteNavigation(site.id, area, toInput(tree))), {
    successMessage: t('sites.settings.saved'),
    invalidate: [siteKeys.all],
    onSuccess: () => setDirty(false),
  })

  const update = (next: EditNode[]) => {
    setTree([...next])
    setDirty(true)
  }
  const current = selected ? find(tree, selected) : null

  const add = (asChild: boolean) => {
    const node: EditNode = { key: newKey(), title: t('sites.nav.newLink'), targetKind: 'url', url: '/', openInNewTab: false, audiences: [], titleTranslations: {}, children: [] }
    if (asChild && current) {
      if (current.depth >= maxDepth) return
      current.node.children.push(node)
    } else if (current) current.list.splice(current.index + 1, 0, node)
    else tree.push(node)
    update(tree)
    setSelected(node.key)
  }
  const move = (delta: number) => {
    if (!current) return
    const j = current.index + delta
    if (j < 0 || j >= current.list.length) return
    const [n] = current.list.splice(current.index, 1)
    current.list.splice(j, 0, n!)
    update(tree)
  }
  const remove = () => {
    if (!current) return
    current.list.splice(current.index, 1)
    setSelected(undefined)
    update(tree)
  }
  const patch = (p: Partial<EditNode>) => {
    if (!current) return
    Object.assign(current.node, p)
    update(tree)
  }

  const onDrop: TreeProps['onDrop'] = (info) => {
    const dragKey = String(info.dragNode.key)
    const dropKey = String(info.node.key)
    const from = find(tree, dragKey)
    if (!from) return
    const [moving] = from.list.splice(from.index, 1)
    const target = find(tree, dropKey)
    if (!target || !moving) return
    if (!info.dropToGap) {
      if (target.depth + depthOf([moving]) > maxDepth) {
        from.list.splice(from.index, 0, moving)
        return
      }
      target.node.children.unshift(moving)
    } else {
      if (target.depth - 1 + depthOf([moving]) > maxDepth) {
        from.list.splice(from.index, 0, moving)
        return
      }
      const pos = info.dropPosition - Number(info.node.pos.split('-').pop())
      target.list.splice(pos > 0 ? target.index + 1 : target.index, 0, moving)
    }
    update(tree)
  }

  const treeData = useMemo(() => {
    const map = (list: EditNode[]): NonNullable<TreeProps['treeData']> => list.map((n) => ({ key: n.key, title: n.title || '—', children: map(n.children) }))
    return map(tree)
  }, [tree])
  const libraries = contents.data?.libraries ?? []
  const languages = [site.languages.default, ...site.languages.translations]

  return (
    <Row gutter={16}>
      <Col xs={24} md={10}>
        <Card
          size="small"
          title={area === 'footer' ? t('sites.nav.footerTitle') : t('sites.nav.title')}
          extra={
            <Space size={4}>
              <Button size="small" icon={<PlusOutlined />} onClick={() => add(false)} disabled={!site.rights.design}>
                {t('sites.nav.add')}
              </Button>
              <Button size="small" onClick={() => add(true)} disabled={!site.rights.design || !current || current.depth >= maxDepth}>
                {t('sites.nav.addChild')}
              </Button>
            </Space>
          }
        >
          {tree.length === 0 ? (
            <Empty description={t('sites.nav.empty')} />
          ) : (
            <Tree draggable={site.rights.design} blockNode defaultExpandAll treeData={treeData} selectedKeys={selected ? [selected] : []} onSelect={(k) => setSelected(k[0] as string | undefined)} onDrop={onDrop} />
          )}
          <Space style={{ marginTop: 12 }}>
            <Button size="small" icon={<ArrowUpOutlined />} aria-label={t('sites.nav.moveUp')} disabled={!current} onClick={() => move(-1)} />
            <Button size="small" icon={<ArrowDownOutlined />} aria-label={t('sites.nav.moveDown')} disabled={!current} onClick={() => move(1)} />
            <Button size="small" danger icon={<DeleteOutlined />} disabled={!current} onClick={remove}>
              {t('common.delete')}
            </Button>
          </Space>
          <Typography.Paragraph type="secondary" style={{ marginTop: 8, fontSize: 12 }}>
            {t('sites.nav.limits', { levels: maxDepth })}
          </Typography.Paragraph>
        </Card>
      </Col>
      <Col xs={24} md={14}>
        {current ? (
          <Card size="small" title={t('sites.nav.editLink')}>
            <Form layout="vertical" disabled={!site.rights.design}>
              <Form.Item label={t('sites.nav.linkTitle')} required>
                <Input value={current.node.title} maxLength={255} onChange={(e) => patch({ title: e.target.value })} />
              </Form.Item>
              <Form.Item label={t('sites.nav.target')}>
                <Select
                  value={current.node.targetKind}
                  onChange={(v: EditNode['targetKind']) => patch({ targetKind: v, targetId: null })}
                  options={(['url', 'page', 'library', 'label'] as const).map((k) => ({ value: k, label: t(`sites.nav.targets.${k}`) }))}
                />
              </Form.Item>
              {current.node.targetKind === 'url' && (
                <Form.Item label={t('sites.nav.url')} extra={t('sites.nav.urlHint')}>
                  <Input value={current.node.url ?? ''} onChange={(e) => patch({ url: e.target.value })} />
                </Form.Item>
              )}
              {current.node.targetKind === 'page' && (
                <Form.Item label={t('sites.nav.targets.page')}>
                  <Select showSearch optionFilterProp="label" value={current.node.targetId ?? undefined} onChange={(v: string) => patch({ targetId: v })}
                    options={(pages.data ?? []).map((p) => ({ value: p.id, label: p.title }))} />
                </Form.Item>
              )}
              {current.node.targetKind === 'library' && (
                <Form.Item label={t('sites.nav.library')}>
                  <Select value={current.node.targetId ?? undefined} onChange={(v: string) => patch({ targetId: v })} options={libraries.map((l) => ({ value: l.id, label: l.name }))} />
                </Form.Item>
              )}
              <Form.Item label={t('sites.nav.newTab')}>
                <Switch checked={current.node.openInNewTab} onChange={(v) => patch({ openInNewTab: v })} />
              </Form.Item>
              {languages.length > 1 && (
                <Form.Item label={t('sites.nav.translations')}>
                  <Space orientation="vertical" style={{ width: '100%' }}>
                    {languages
                      .filter((l) => l !== site.languages.default)
                      .map((l) => (
                        <AddonInput
                          key={l}
                          addonBefore={l}
                          value={current.node.titleTranslations?.[l] ?? ''}
                          onChange={(e) => patch({ titleTranslations: { ...(current.node.titleTranslations ?? {}), [l]: e.target.value } })}
                        />
                      ))}
                  </Space>
                </Form.Item>
              )}
              <Form.Item label={t('sites.nav.audiences')} extra={t('sites.nav.audiencesHint')}>
                <Select
                  mode="multiple"
                  allowClear
                  value={current.node.audiences ?? []}
                  onChange={(v: string[]) => patch({ audiences: v })}
                  options={(groups.data?.items ?? []).map((g) => ({ value: g.id, label: g.name }))}
                />
              </Form.Item>
            </Form>
          </Card>
        ) : (
          <Card size="small">
            <Typography.Text type="secondary">{t('sites.nav.selectHint')}</Typography.Text>
          </Card>
        )}
        <Button type="primary" style={{ marginTop: 12 }} disabled={!dirty || !site.rights.design} loading={save.isPending} onClick={() => save.mutate()}>
          {t('common.save')}
        </Button>
      </Col>
    </Row>
  )
}
