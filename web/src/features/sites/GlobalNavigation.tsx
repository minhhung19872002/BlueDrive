import { useState } from 'react'
import { Button, Drawer, Empty, Menu, Modal, Spin, Typography } from 'antd'
import { AppstoreOutlined, HomeOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { getGlobalNavigation, getSiteByAlias, saveGlobalNavigation, type NavigationNode } from '@/api/sites'
import NavigationEditor from './settings/NavigationEditor'
import { nodeTitle } from './siteLinks'

function toItems(nodes: NavigationNode[], lang: string): { key: string; label: string; children?: ReturnType<typeof toItems> }[] {
  return nodes.map((n) => ({ key: n.id, label: nodeTitle(n, lang), children: n.children.length ? toItems(n.children, lang) : undefined }))
}

function find(nodes: NavigationNode[], id: string): NavigationNode | undefined {
  for (const n of nodes) {
    if (n.id === id) return n
    const c = find(n.children, id)
    if (c) return c
  }
  return undefined
}

/** The organisation's global navigation (spec 6.7.2): a button in the app bar opening the home site's links (audience-trimmed by the server). */
export function GlobalNavigationButton() {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const nav = useQuery({ queryKey: ['global-navigation'], queryFn: () => getGlobalNavigation(), staleTime: 5 * 60_000 })
  if (!nav.data || (!nav.data.homeSiteId && nav.data.nodes.length === 0)) return null
  const go = (n: NavigationNode | undefined) => {
    if (!n) return
    if (n.targetKind === 'url' && n.url) {
      if (/^https?:/i.test(n.url)) window.open(n.url, n.openInNewTab ? '_blank' : '_self', 'noopener,noreferrer')
      else navigate(n.url)
    } else if (n.targetKind === 'site' && n.url) navigate(n.url)
    setOpen(false)
  }
  return (
    <>
      <Button type="text" icon={<AppstoreOutlined />} aria-label={t('hubs.global')} onClick={() => setOpen(true)} />
      <Drawer open={open} onClose={() => setOpen(false)} placement="left" width={320} title={t('hubs.global')}>
        {nav.data.homeSiteAlias && (
          <Link to={`/sites/${nav.data.homeSiteAlias}`} onClick={() => setOpen(false)} className="bs-global-home">
            <HomeOutlined /> {nav.data.homeSiteTitle}
          </Link>
        )}
        <Menu mode="inline" selectable={false} items={toItems(nav.data.nodes, i18n.language)} onClick={({ key }) => go(find(nav.data!.nodes, key))} />
      </Drawer>
    </>
  )
}

/** Editing the global navigation (site administrators): the links live on the home site. */
export function GlobalNavigationEditor({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const nav = useQuery({ queryKey: ['global-navigation', 'edit'], queryFn: () => getGlobalNavigation(true) })
  const alias = nav.data?.homeSiteAlias
  const home = useQuery({ queryKey: ['sites', 'by-alias', alias], queryFn: () => getSiteByAlias(alias!), enabled: !!alias })
  return (
    <Modal open width={760} title={t('hubs.global')} footer={null} onCancel={() => { void qc.invalidateQueries({ queryKey: ['global-navigation'] }); onClose() }}>
      {nav.isLoading || home.isLoading ? <Spin /> : !alias ? <Empty description={t('hubs.noHomeSite')} /> : home.data?.site ? (
        <>
          <Typography.Paragraph type="secondary">{t('hubs.globalHint')}</Typography.Paragraph>
          <NavigationEditor site={home.data.site} area="global" load={async () => (await getGlobalNavigation(true)).nodes} save={saveGlobalNavigation} />
        </>
      ) : null}
    </Modal>
  )
}
