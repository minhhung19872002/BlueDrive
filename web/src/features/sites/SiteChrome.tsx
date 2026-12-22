import { useState, type ReactNode } from 'react'
import { Alert, Avatar, Button, Drawer, Space, Tooltip, Typography } from 'antd'
import { ArrowLeftOutlined, EditOutlined, SettingOutlined, StarFilled, StarOutlined, BarChartOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import SiteSearchBox from '@/features/search/SiteSearchBox'
import { Link } from 'react-router-dom'
import { followSite, siteKeys, type Site } from '@/api/sites'
import { useApiMutation } from '@/hooks/useApiMutation'
import SiteNavMenu from './SiteNavMenu'
import NavigationEditor from './settings/NavigationEditor'
import { nodeHref, nodeTitle, siteTitle } from './siteLinks'
import SiteThemeScope from './SiteThemeScope'

const RTL = ['ar', 'he']

function initials(title: string) {
  return title
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0]!.toUpperCase())
    .join('')
}

/** SharePoint's "Edit" at the end of the site navigation (SP-280): the navigation editor in a panel, without going to settings. */
function NavEditButton({ site }: { site: Site }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button type="link" size="small" icon={<EditOutlined />} className="bs-nav-edit" onClick={() => setOpen(true)}>
        {t('sites.nav.edit')}
      </Button>
      <Drawer open={open} onClose={() => setOpen(false)} title={t('sites.nav.editTitle')} size={720} destroyOnHidden>
        <NavigationEditor site={site} area="site" />
      </Drawer>
    </>
  )
}

interface Props {
  site: Site
  children: ReactNode
  /** Navigation key to highlight. */
  selected?: string
}

/**
 * A site's frame (S-103, S-104, S-704): header in one of four layouts with the theme's background or an image, the site navigation
 * (horizontal or vertical), the read-only / locked banner, the content and — on communication sites — the footer.
 */
export default function SiteChrome({ site, children, selected }: Props) {
  const { t, i18n } = useTranslation()
  const header = site.header
  const nav = header.navigation
  const follow = useApiMutation(() => followSite(site.id, !site.following), {
    successMessage: () => (site.following ? t('sites.unfollowed') : t('sites.followed')),
    invalidate: [siteKeys.all],
  })
  const bgClass = header.background.kind === 'image' ? 'bs-header-image' : header.background.kind === 'theme' ? `bs-header-${header.background.themeColor}` : ''
  const bgStyle =
    header.background.kind === 'image' && site.headerImageUrl
      ? {
          backgroundImage: `linear-gradient(rgba(0,0,0,${header.background.overlay / 100}), rgba(0,0,0,${header.background.overlay / 100})), url("${site.headerImageUrl}")`,
          backgroundPosition: `${header.background.focalX}% ${header.background.focalY}%`,
        }
      : undefined
  const logo = site.logoUrl ? (
    <img src={site.logoUrl} alt="" className="bs-logo-img" />
  ) : (
    <Avatar shape="square" size={header.layout === 'minimal' ? 32 : 48} className="bs-logo-fallback">
      {initials(siteTitle(site, i18n.language))}
    </Avatar>
  )
  const rtl = RTL.includes(site.languages.default)
  const horizontalNav = !nav.hidden && nav.orientation === 'horizontal'
  const verticalNav = !nav.hidden && nav.orientation === 'vertical' && site.navigation.length > 0

  // Personal lists (SP-231): no site to show around them, only the way back.
  if (site.isPersonal)
    return (
      <SiteThemeScope palette={site.theme.palette} dark={site.theme.isDark} rtl={rtl}>
        <div className="bs-body">
          <div className="bs-main">
            <Link to="/lists">
              <ArrowLeftOutlined aria-hidden /> {t('lists.recent.title')}
            </Link>
            {children}
          </div>
        </div>
      </SiteThemeScope>
    )

  return (
    <SiteThemeScope palette={site.theme.palette} dark={site.theme.isDark} fonts={site.fonts} rtl={rtl}>
      {site.hub && (
        <nav className="bs-hub-bar" aria-label={t('hubs.bar', { hub: site.hub.title })}>
          <Link to={`/sites/${site.hub.alias}`} className="bs-hub-title">{site.hub.title}</Link>
          {site.hub.navigation.length > 0 && <SiteNavMenu site={site} nodes={site.hub.navigation} orientation="horizontal" menuStyle="cascading" selected={undefined} />}
        </nav>
      )}
      <header className={`bs-header bs-header-${header.layout} ${bgClass}`} style={bgStyle}>
        <div className="bs-header-row">
          {/* With the title shown the logo repeats its link: kept out of the tab order and the accessibility tree (read once). */}
          <Link to={`/sites/${site.alias}`} className="bs-logo" {...(header.hideTitle ? {} : { tabIndex: -1, 'aria-hidden': true })}>
            {/* The initials are decoration: the link is named by the site's title (WCAG 2.5.3 label in name). */}
            <span aria-hidden="true">{logo}</span>
            <span className="bs-sr-only">{siteTitle(site, i18n.language)}</span>
          </Link>
          {!header.hideTitle && (
            <div className="bs-title-block">
              <Link to={`/sites/${site.alias}`} className="bs-title">
                {siteTitle(site, i18n.language)}
              </Link>
              {header.layout === 'extended' && site.description && <div className="bs-subtitle">{site.description}</div>}
            </div>
          )}
          {horizontalNav && header.layout !== 'standard' && header.layout !== 'extended' && (
            <>
              <SiteNavMenu site={site} nodes={site.navigation} orientation="horizontal" menuStyle={nav.style} selected={selected} />
              {site.rights.design && <NavEditButton site={site} />}
            </>
          )}
          <Space className="bs-header-actions">
            <SiteSearchBox siteId={site.id} className="bs-header-search" />
            <Tooltip title={site.following ? t('sites.unfollow') : t('sites.follow')}>
              <Button
                type="text"
                aria-pressed={site.following}
                aria-label={site.following ? t('sites.unfollow') : t('sites.follow')}
                icon={site.following ? <StarFilled /> : <StarOutlined />}
                loading={follow.isPending}
                onClick={() => follow.mutate()}
              />
            </Tooltip>
            {site.rights.viewAnalytics && (
              <Tooltip title={t('analytics.siteTitle')}>
                <Link to={`/sites/${site.alias}/analytics`} aria-label={t('analytics.siteTitle')} className="bs-icon-link">
                  <BarChartOutlined aria-hidden />
                </Link>
              </Tooltip>
            )}
            {(site.rights.manage || site.rights.design || site.rights.administer) && (
              <Tooltip title={t('sites.settings.title')}>
                <Link to={`/sites/${site.alias}/settings`} aria-label={t('sites.settings.title')} className="bs-icon-link">
                  <SettingOutlined aria-hidden />
                </Link>
              </Tooltip>
            )}
          </Space>
        </div>
        {horizontalNav && (header.layout === 'standard' || header.layout === 'extended') && (
          <div className="bs-header-navrow">
            <SiteNavMenu site={site} nodes={site.navigation} orientation="horizontal" menuStyle={nav.style} selected={selected} />
            {site.rights.design && <NavEditButton site={site} />}
          </div>
        )}
      </header>
      {site.lockState === 'read_only' && <Alert type="warning" banner title={t('sites.readOnlyBanner')} />}
      {site.status === 'archived' && <Alert type="info" banner title={t('sites.archivedBanner')} />}
      <div className={verticalNav ? 'bs-body bs-body-with-nav' : 'bs-body'}>
        {verticalNav && (
          <aside className="bs-quicklaunch">
            <SiteNavMenu site={site} nodes={site.navigation} orientation="vertical" menuStyle="cascading" selected={selected} />
            {site.rights.design && <NavEditButton site={site} />}
          </aside>
        )}
        {/* The app shell already has the page's <main> landmark: a second one would be nested. */}
        <div className="bs-main">{children}</div>
      </div>
      {site.type === 'communication' && site.footer.enabled && (
        <footer className={`bs-footer bs-footer-${site.footer.layout}`}>
          <div className="bs-footer-brand">
            {site.footerLogoUrl && <img src={site.footerLogoUrl} alt="" className="bs-footer-logo" />}
            <Typography.Text strong style={{ color: 'inherit' }}>
              {site.footer.displayName || siteTitle(site, i18n.language)}
            </Typography.Text>
          </div>
          <div className="bs-footer-links">
            {site.footerNavigation.map((col) => (
              <div key={col.id} className="bs-footer-column">
                <FooterLink site={site} node={col} strong={site.footer.layout === 'extended'} lang={i18n.language} />
                {site.footer.layout === 'extended' &&
                  col.children.map((leaf) => <FooterLink key={leaf.id} site={site} node={leaf} lang={i18n.language} />)}
              </div>
            ))}
          </div>
        </footer>
      )}
    </SiteThemeScope>
  )
}

function FooterLink({ site, node, strong, lang }: { site: Site; node: Site['navigation'][number]; strong?: boolean; lang: string }) {
  const href = nodeHref(site, node)
  const text = nodeTitle(node, lang)
  if (!href) return <span className={strong ? 'bs-footer-heading' : undefined}>{text}</span>
  return href.startsWith('/') ? (
    <Link to={href} className={strong ? 'bs-footer-heading' : 'bs-footer-link'} target={node.openInNewTab ? '_blank' : undefined}>
      {text}
    </Link>
  ) : (
    <a href={href} className={strong ? 'bs-footer-heading' : 'bs-footer-link'} target={node.openInNewTab ? '_blank' : undefined} rel="noopener noreferrer">
      {text}
    </a>
  )
}
