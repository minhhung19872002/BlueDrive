import { useState } from 'react'
import { Alert, Spin, Switch, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { codeLanguage } from '../utils'

const MAX_BYTES = 1024 * 1024
/** Colouring is skipped above this many characters: highlight.js on a whole megabyte freezes the page for seconds. */
const MAX_HIGHLIGHT = 300_000

/** Colours source code with highlight.js, loaded only when a source file is opened (OD-125). Returns escaped HTML, or null. */
async function highlight(text: string, language: string | null): Promise<string | null> {
  if (!language || text.length > MAX_HIGHLIGHT) return null
  const { default: hljs } = await import('highlight.js/lib/common')
  if (language === 'powershell' && !hljs.getLanguage('powershell')) hljs.registerLanguage('powershell', (await import('highlight.js/lib/languages/powershell')).default)
  if (language === 'dockerfile' && !hljs.getLanguage('dockerfile')) hljs.registerLanguage('dockerfile', (await import('highlight.js/lib/languages/dockerfile')).default)
  try {
    return hljs.highlight(text, { language, ignoreIllegals: true }).value
  } catch {
    return null
  }
}

/** Text preview: fetches at most the first 1 MB through a Range request on the signed URL; source files get syntax colours and line numbers. */
export default function TextPreview({ url, sizeBytes, name }: { url: string; sizeBytes: number; name: string }) {
  const { t } = useTranslation()
  const language = codeLanguage(name)
  const [wrap, setWrap] = useState(!language)
  const text = useQuery({
    queryKey: ['text-preview', url, language],
    queryFn: async () => {
      const res = await fetch(url, { headers: { Range: `bytes=0-${MAX_BYTES - 1}` } })
      if (!res.ok) throw new Error(t('viewer.textFailed'))
      const buf = await res.arrayBuffer()
      const body = new TextDecoder('utf-8').decode(buf.slice(0, MAX_BYTES))
      return { body, html: await highlight(body, language) }
    },
    staleTime: Infinity,
    retry: 0,
  })
  if (text.isLoading) return <Spin />
  if (text.isError || !text.data) return <Alert type="warning" showIcon title={t('viewer.textFailed')} />
  const { body, html } = text.data
  // Wrapped lines take several rows, so the number gutter only lines up when lines are not wrapped.
  const lines = language && !wrap ? body.split('\n').length : 0
  return (
    <div className="bd-text-preview">
      {sizeBytes > MAX_BYTES && <Alert type="info" showIcon title={t('viewer.textTruncated')} style={{ marginBottom: 8 }} />}
      {language && (
        <div className="bd-text-preview-bar">
          <Typography.Text type="secondary">{language}</Typography.Text>
          <label>
            <Switch size="small" checked={wrap} onChange={setWrap} /> {t('viewer.wrapLines')}
          </label>
        </div>
      )}
      <pre className={`${language ? 'bd-code hljs' : ''} ${wrap ? '' : 'bd-code-nowrap'}`} aria-label={language ?? undefined}>
        {lines > 0 && (
          <span className="bd-code-lines" aria-hidden>
            {Array.from({ length: lines }, (_, i) => i + 1).join('\n')}
          </span>
        )}
        {/* highlight.js escapes the text itself; nothing else is injected. */}
        {html ? <code dangerouslySetInnerHTML={{ __html: html }} /> : <code>{body}</code>}
      </pre>
    </div>
  )
}
