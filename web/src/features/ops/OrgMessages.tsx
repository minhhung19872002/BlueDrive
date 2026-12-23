import { useEffect, useState } from 'react'
import { Alert, Button, Space, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { qk } from '@/api/queryKeys'
import { getOrgMessages, reportOrgMessage, type OrgMessage } from '@/api/system'

const CLOSED_KEY = 'bd.closedOrgMessages'
const REFRESH = 5 * 60_000

/** Kept in the browser too: BlueAdmin may not have heard of it (its answer is dropped when it fails). */
function readClosed(): string[] {
  try {
    const parsed: unknown = JSON.parse(localStorage.getItem(CLOSED_KEY) ?? '[]')
    return Array.isArray(parsed) ? parsed.filter((x): x is string => typeof x === 'string') : []
  } catch {
    return []
  }
}

/** Shown messages already reported by this page. */
const reported = new Set<string>()

/** The next refresh: when a message ends if that comes first, so none stays past its time. */
function nextRefresh(items: OrgMessage[] | undefined): number {
  const ends = (items ?? []).flatMap((m) => (m.endAt ? [Date.parse(m.endAt) - Date.now()] : [])).filter((ms) => ms > 0)
  return Math.max(1000, Math.min(REFRESH, ...ends.map((ms) => ms + 500)))
}

/** Short messages the organization's administrator wrote in BlueAdmin (P-DRIVE-16): text only, nothing when BlueAdmin does not answer. */
export default function OrgMessages() {
  const { t, i18n } = useTranslation()
  const [closed, setClosed] = useState<string[]>(readClosed)
  const { data } = useQuery({
    queryKey: qk.orgMessages(i18n.language),
    queryFn: getOrgMessages,
    staleTime: REFRESH,
    refetchInterval: (q) => nextRefresh(q.state.data),
    retry: false,
  })
  const visible = (data ?? []).filter((m) => !closed.includes(m.id))
  const ids = visible.map((m) => m.id).join(' ')

  // Counted once really on screen: not while the tab is in the background.
  useEffect(() => {
    if (!ids) return
    const report = () => {
      if (document.visibilityState !== 'visible') return
      for (const id of ids.split(' ')) {
        if (reported.has(id)) continue
        reported.add(id)
        reportOrgMessage(id, 'SHOWN')
      }
    }
    report()
    document.addEventListener('visibilitychange', report)
    return () => document.removeEventListener('visibilitychange', report)
  }, [ids])

  if (visible.length === 0) return null

  const close = (id: string) => {
    reportOrgMessage(id, 'DISMISSED')
    const next = [...closed, id].slice(-50)
    setClosed(next)
    try {
      localStorage.setItem(CLOSED_KEY, JSON.stringify(next))
    } catch {
      // Storage unavailable (private mode): BlueAdmin remembers it.
    }
  }

  return (
    <Space orientation="vertical" size={8} style={{ width: '100%', marginBottom: 16 }} className="no-print" role="region" aria-label={t('ops.orgMessages.region')}>
      {visible.map((m) => (
        <Alert
          key={m.id}
          type={m.urgent ? 'warning' : 'info'}
          showIcon
          closable={{ 'aria-label': t('ops.orgMessages.close', { title: m.title }) }}
          onClose={() => close(m.id)}
          title={<Typography.Text strong>{m.title}</Typography.Text>}
          description={
            <>
              {m.body && <div style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{m.body}</div>}
              {m.buttonUrl && (
                <Button size="small" style={{ marginTop: 8 }} href={m.buttonUrl} target="_blank" rel="noopener noreferrer" onClick={() => reportOrgMessage(m.id, 'CLICKED')}>
                  {m.buttonText}
                </Button>
              )}
            </>
          }
        />
      ))}
    </Space>
  )
}
