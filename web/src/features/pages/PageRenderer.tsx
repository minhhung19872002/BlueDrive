import { useMemo, type ReactNode } from 'react'
import { Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import type { Page, PageContent, PageSection, TitleArea, WebPart } from '@/api/pages'
import type { Site } from '@/api/sites'
import { formatDateTime } from '@/utils/format'
import { arrange, gridStyle } from './flexGrid'
import { SECTION_COLUMNS, withAnchors } from './pageLayout'
import { useFileUrl, WebPartEnvContext, type WebPartEnv } from './webparts/context'
import { webParts } from './webparts/registry'

export function WebPartView({ wp }: { wp: WebPart }) {
  const def = webParts[wp.type]
  if (!def) return null
  const View = def.View
  return <View props={wp.props} />
}

export function TitleAreaView({ area, page, title, editTitle }: { area: TitleArea; page?: Page; title: string; editTitle?: ReactNode }) {
  const { t } = useTranslation()
  const image = useFileUrl(area.style === 'image' || area.style === 'overlap' ? area.imageFileId : undefined)
  if (area.hidden) return null
  const author = area.authorName || (area.showAuthor ? page?.summary.authorName : undefined)
  const date = area.showPublishedDate ? page?.summary.publishedAt : undefined
  return (
    <header
      // An image layout without its image reads like the plain one (white text needs the image's dark overlay).
      className={`bs-titlearea bs-titlearea-${(area.style === 'image' || area.style === 'overlap') && !image ? 'plain' : area.style} ${area.alignment === 'center' ? 'bs-center' : ''}`}
      style={image ? { backgroundImage: `linear-gradient(transparent 30%, rgba(0,0,0,.6)), url("${image}")`, backgroundPosition: `${area.focalX ?? 50}% ${area.focalY ?? 50}%` } : undefined}
    >
      {area.showTopicHeader && area.topicHeader && <div className="bs-topic">{area.topicHeader}</div>}
      {editTitle ?? <h1 className="bs-page-title">{title}</h1>}
      {(author || date) && (
        <div className="bs-byline">
          {author && <span>{t('pages.by', { name: author })}</span>}
          {date && <span>{formatDateTime(date)}</span>}
        </div>
      )}
    </header>
  )
}

function SectionView({ section }: { section: PageSection }) {
  const bg = section.background?.kind && section.background.kind !== 'none' ? `bs-bg-${section.background.kind}` : ''
  const image = useFileUrl(section.background?.kind === 'image' ? section.background.imageFileId : undefined)
  const body = section.layout === 'flexible' ? (
    <div className="bs-flex-grid">
      {arrange(section.columns.flatMap((c) => c.webParts)).map(({ wp, grid }) => (
        <div key={wp.id} className="bs-flex-item" style={gridStyle(grid)}>
          <div className="bs-webpart" data-type={wp.type}>
            <WebPartView wp={wp} />
          </div>
        </div>
      ))}
    </div>
  ) : (
    <div className={`bs-section-grid bs-section-${section.layout}`} style={{ gridTemplateColumns: SECTION_COLUMNS[section.layout] }}>
      {section.columns.map((c, i) => (
        <div key={i} className="bs-column">
          {c.webParts.map((w) => (
            <div key={w.id} className="bs-webpart" data-type={w.type}>
              <WebPartView wp={w} />
            </div>
          ))}
        </div>
      ))}
    </div>
  )
  const style = image ? { backgroundImage: `linear-gradient(rgba(0,0,0,${(section.background?.overlay ?? 40) / 100}),rgba(0,0,0,${(section.background?.overlay ?? 40) / 100})), url("${image}")` } : undefined
  return (
    <section className={`bs-section ${bg} ${image ? 'bs-bg-image' : ''} ${section.layout === 'fullWidth' ? 'bs-section-full' : ''}`} style={style}>
      {section.collapsible?.enabled ? (
        <details open={section.collapsible.expanded !== false} className="bs-collapsible">
          <summary>
            <Typography.Title level={3} style={{ display: 'inline', margin: 0 }}>
              {section.collapsible.title || '…'}
            </Typography.Title>
          </summary>
          {body}
        </details>
      ) : (
        body
      )}
    </section>
  )
}

/** The canvas of a page as readers see it: title area, sections (a vertical section on the right on wide screens), web parts. */
export default function PageRenderer({ site, page, content, title }: { site: Site; page?: Page; content: PageContent; title: string }) {
  const prepared = useMemo(() => withAnchors(content), [content])
  const env: WebPartEnv = { site, page, media: page?.media ?? {}, editing: false, headings: prepared.headings }
  const vertical = prepared.content.sections.find((s) => s.vertical)
  const main = prepared.content.sections.filter((s) => !s.vertical)
  return (
    <WebPartEnvContext.Provider value={env}>
      <article className="bs-page" lang={page?.summary.language}>
        {prepared.content.titleArea && <TitleAreaView area={prepared.content.titleArea} page={page} title={title} />}
        <div className={vertical ? 'bs-page-body bs-with-vertical' : 'bs-page-body'}>
          <div className="bs-page-main">
            {main.map((s) => (
              <SectionView key={s.id} section={s} />
            ))}
          </div>
          {vertical && (
            <aside className="bs-page-vertical">
              <SectionView section={vertical} />
            </aside>
          )}
        </div>
      </article>
    </WebPartEnvContext.Provider>
  )
}
