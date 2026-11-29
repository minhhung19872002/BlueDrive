import { useMemo } from 'react'
import { Dropdown, Menu, Typography, type MenuProps } from 'antd'
import { DownOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { NavigationNode, Site } from '@/api/sites'
import { nodeHref, nodeTitle, useOpenLink } from './siteLinks'

interface Props {
  site: Site
  nodes: NavigationNode[]
  orientation: 'horizontal' | 'vertical'
  menuStyle: 'cascading' | 'mega'
  selected?: string
}

/** Site navigation (S-704): horizontal cascading or mega menu, or vertical; up to three levels. */
export default function SiteNavMenu({ site, nodes, orientation, menuStyle, selected }: Props) {
  const { i18n, t } = useTranslation()
  const open = useOpenLink()
  const byId = useMemo(() => {
    const map = new Map<string, NavigationNode>()
    const walk = (list: NavigationNode[]) => list.forEach((n) => (map.set(n.id, n), walk(n.children)))
    walk(nodes)
    return map
  }, [nodes])

  const toItem = (n: NavigationNode): NonNullable<MenuProps['items']>[number] => {
    const label = nodeTitle(n, i18n.language)
    if (n.children.length > 0) return { key: n.id, label, children: n.children.map(toItem) }
    return { key: n.id, label, disabled: n.targetKind === 'label' }
  }
  const onClick: MenuProps['onClick'] = ({ key }) => {
    const n = byId.get(key)
    if (n) open(nodeHref(site, n), n.openInNewTab)
  }

  if (nodes.length === 0) return null
  if (orientation === 'vertical')
    return (
      <nav aria-label={t('sites.nav.label')}>
        <Menu mode="inline" items={nodes.map(toItem)} onClick={onClick} selectedKeys={selected ? [selected] : []} className="bs-nav-vertical" />
      </nav>
    )
  if (menuStyle === 'cascading')
    return (
      <nav aria-label={t('sites.nav.label')} className="bs-nav-horizontal">
        <Menu mode="horizontal" items={nodes.map(toItem)} onClick={onClick} selectedKeys={selected ? [selected] : []} />
      </nav>
    )
  // Mega menu: a top link opens a panel with its sub-links as columns.
  return (
    <nav aria-label={t('sites.nav.label')} className="bs-nav-horizontal bs-nav-mega">
      {nodes.map((n) =>
        n.children.length === 0 ? (
          <button key={n.id} type="button" className="bs-nav-link" disabled={n.targetKind === 'label'} onClick={() => open(nodeHref(site, n), n.openInNewTab)}>
            {nodeTitle(n, i18n.language)}
          </button>
        ) : (
          <Dropdown
            key={n.id}
            trigger={['click', 'hover']}
            dropdownRender={() => (
              <div className="bs-mega-panel" role="menu">
                {n.children.map((col) => (
                  <div key={col.id} className="bs-mega-column">
                    <button type="button" className="bs-mega-heading" disabled={!nodeHref(site, col)} onClick={() => open(nodeHref(site, col), col.openInNewTab)}>
                      {nodeTitle(col, i18n.language)}
                    </button>
                    {col.children.map((leaf) => (
                      <button key={leaf.id} type="button" className="bs-mega-link" role="menuitem" onClick={() => open(nodeHref(site, leaf), leaf.openInNewTab)}>
                        {nodeTitle(leaf, i18n.language)}
                      </button>
                    ))}
                  </div>
                ))}
              </div>
            )}
          >
            <button type="button" className="bs-nav-link" aria-haspopup="menu">
              <Typography.Text style={{ color: 'inherit' }}>{nodeTitle(n, i18n.language)}</Typography.Text> <DownOutlined style={{ fontSize: 10 }} />
            </button>
          </Dropdown>
        ),
      )}
    </nav>
  )
}
