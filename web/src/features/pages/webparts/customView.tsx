import { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, Form, Input, InputNumber, Select, Spin, Switch } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listCustomWebParts, startWebPartSession, type WebPartSession } from '@/api/webparts'
import { useWebPartEnv } from './context'

/**
 * Third-party web part (Phase 10). The package runs in an iframe with `sandbox="allow-scripts …"` and no `allow-same-origin`, served with a CSP
 * sandbox: its origin is opaque, so it cannot read BlueSite's cookies, storage or this page. Protocol (docs/bluesite-api.md):
 * the frame posts `bluesite:ready`; BlueSite answers `bluesite:init` with a short-lived token limited to the declared scopes and this site;
 * the frame may post `bluesite:resize` and `bluesite:token` (a fresh token). Messages are only answered when they come from this frame's
 * window with the opaque origin "null" — if the frame navigates elsewhere, it gets nothing.
 */
export function CustomWebPartView({ props }: { props: Record<string, unknown> }) {
  const { t, i18n } = useTranslation()
  const { site, page, editing } = useWebPartEnv()
  const key = props.key as string | undefined
  const frame = useRef<HTMLIFrameElement>(null)
  const [height, setHeight] = useState<number | null>(null)
  const session = useQuery({
    queryKey: ['webpart-session', key, site.id],
    queryFn: () => startWebPartSession(key!, site.id, page?.summary.id),
    enabled: !!key,
    staleTime: 5 * 60_000,
    retry: 0,
  })
  const current = useRef<WebPartSession | undefined>(undefined)
  useEffect(() => {
    current.current = session.data
  }, [session.data])
  const properties = (props.properties as Record<string, unknown> | undefined) ?? {}
  const propsJson = JSON.stringify(properties)

  const post = useCallback((message: Record<string, unknown>) => frame.current?.contentWindow?.postMessage(message, '*'), [])

  const init = useCallback(() => {
    const s = current.current
    if (!s) return
    post({
      type: 'bluesite:init', token: s.token, expiresAt: s.expiresAt, apiBase: `${window.location.origin}/api/v1/public`, siteId: site.id, pageId: page?.summary.id ?? null,
      properties: JSON.parse(propsJson), locale: i18n.language, editing,
    })
  }, [post, site.id, page?.summary.id, propsJson, i18n.language, editing])

  useEffect(() => {
    const onMessage = async (e: MessageEvent) => {
      if (e.source !== frame.current?.contentWindow || e.origin !== 'null' || typeof e.data !== 'object' || e.data === null) return
      const data = e.data as { type?: string; height?: number }
      if (data.type === 'bluesite:ready') init()
      else if (data.type === 'bluesite:resize' && typeof data.height === 'number') setHeight(Math.min(3000, Math.max(80, Math.round(data.height))))
      else if (data.type === 'bluesite:token' && key) {
        const fresh = await startWebPartSession(key, site.id, page?.summary.id)
        current.current = fresh
        post({ type: 'bluesite:token', token: fresh.token, expiresAt: fresh.expiresAt })
      }
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
  }, [init, post, key, site.id, page?.summary.id])

  // Properties changed in the editor: the running frame gets them again.
  useEffect(() => {
    init()
  }, [init, session.data])

  if (!key) return <Alert type="info" showIcon message={t('pages.custom.choose')} />
  if (session.isError) return <Alert type="warning" showIcon message={t('pages.custom.unavailable')} />
  if (!session.data) return <Spin />
  return (
    <div className="bs-custom-webpart">
      {props.title ? <h3>{String(props.title)}</h3> : null}
      <iframe
        ref={frame}
        title={String(props.title ?? key)}
        src={session.data.frameUrl}
        sandbox="allow-scripts allow-forms allow-popups"
        referrerPolicy="no-referrer"
        style={{ width: '100%', height: height ?? session.data.height, border: 0 }}
      />
    </div>
  )
}

/** Pane: the approved package (toolbox of allowed custom web parts, spec 7.4). */
export function CustomWebPartPicker({ value, onChange }: { value?: string; onChange: (v: string) => void }) {
  const { t } = useTranslation()
  const parts = useQuery({ queryKey: ['custom-webparts'], queryFn: () => listCustomWebParts() })
  return (
    <Select
      value={value}
      onChange={onChange}
      loading={parts.isLoading}
      style={{ width: '100%' }}
      placeholder={t('pages.custom.choose')}
      notFoundContent={t('pages.custom.none')}
      options={(parts.data ?? []).map((p) => ({ value: p.key, label: `${p.name} (${p.version})` }))}
    />
  )
}

/** Pane: the package's declared properties (flat: text, number, true/false). */
export function CustomPropertiesEditor({ webPartKey, value, onChange }: { webPartKey?: string; value?: Record<string, unknown>; onChange: (v: Record<string, unknown>) => void }) {
  const { t } = useTranslation()
  const parts = useQuery({ queryKey: ['custom-webparts'], queryFn: () => listCustomWebParts(), enabled: !!webPartKey })
  const part = parts.data?.find((p) => p.key === webPartKey)
  if (!part || part.properties.length === 0) return <span className="bs-muted">{t('pages.custom.noProperties')}</span>
  const values = value ?? {}
  const set = (k: string, v: unknown) => onChange({ ...values, [k]: v })
  return (
    <>
      {part.properties.map((p) => (
        <Form.Item key={p.key} label={p.label} style={{ marginBottom: 8 }}>
          {p.type === 'boolean' ? (
            <Switch checked={values[p.key] === true} onChange={(v) => set(p.key, v)} />
          ) : p.type === 'number' ? (
            <InputNumber value={values[p.key] as number | undefined} onChange={(v) => set(p.key, v ?? undefined)} style={{ width: '100%' }} />
          ) : (
            <Input value={(values[p.key] as string) ?? ''} onChange={(e) => set(p.key, e.target.value)} maxLength={2000} />
          )}
        </Form.Item>
      ))}
    </>
  )
}
