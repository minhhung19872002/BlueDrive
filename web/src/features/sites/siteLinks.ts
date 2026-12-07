import type { CSSProperties } from 'react'
import { useNavigate } from 'react-router-dom'
import type { NavigationNode, Site, ThemePalette } from '@/api/sites'

/** The address a navigation link opens (objects are resolved here so a moved library keeps working). */
export function nodeHref(site: Pick<Site, 'alias'>, n: NavigationNode): string | null {
  switch (n.targetKind) {
    case 'url':
    case 'site':
      return n.url ?? null
    case 'library':
      return `/sites/${site.alias}/lib/${n.targetId}`
    case 'page':
      return `/sites/${site.alias}/pages/${n.targetId}`
    case 'list':
      return `/sites/${site.alias}/lists/${n.targetId}`
    default:
      return null
  }
}

/** The site's title in the viewer's language when the site has a translation of it (S-208). */
export function siteTitle(site: { title: string; languages: { titles?: Record<string, string> } }, lang: string): string {
  return site.languages.titles?.[lang.split('-')[0]] || site.title
}

/** A link's title in the viewer's language when the site has a translation of it. */
export function nodeTitle(n: NavigationNode, lang: string): string {
  return n.titleTranslations?.[lang] || n.title
}

export function useOpenLink() {
  const navigate = useNavigate()
  return (href: string | null, newTab: boolean) => {
    if (!href) return
    if (newTab || /^https?:|^mailto:/i.test(href)) window.open(href, newTab ? '_blank' : '_self', 'noopener,noreferrer')
    else navigate(href)
  }
}

/** CSS variables of a site's theme: every colour of the site goes through them (spec 14.9). */
export function themeVariables(p: ThemePalette): CSSProperties {
  return {
    '--site-primary': p.primary,
    '--site-on-primary': p.onPrimary,
    '--site-accent': p.accent,
    '--site-bg': p.background,
    '--site-text': p.text,
    '--site-soft': p.soft,
    '--site-neutral': p.neutral,
    '--site-link': p.link,
  } as CSSProperties
}

/** Lower case, no accents, dashes for spaces: a first address from the site name (the server checks it again). */
export function suggestAlias(title: string): string {
  return title
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/[đĐ]/g, 'd')
    .toLowerCase()
    .replace(/[^a-z0-9_-]+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^[-.]+|[-.]+$/g, '')
    .slice(0, 60)
}
