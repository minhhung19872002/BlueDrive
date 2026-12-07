import { useEffect, useMemo, useState } from 'react'
import { Alert, Breadcrumb, Button, Checkbox, Flex, Spin, Tabs, Typography } from 'antd'
import { FileOutlined, FolderOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import { listItems, listRecent } from '@/api/drive'
import { api } from '@/api/client'
import { listSharedWithMe } from '@/api/sharing'
import SimpleList from '@/components/SimpleList'
import { useAuthStore } from '@/stores/auth'
import type { DriveItem } from '@/types/drive'
import { formatBytes } from '@/utils/format'

/** What the opener receives (BlueMail D2): `bluedrive.picker.picked` with the files, or `bluedrive.picker.cancelled`. */
export interface PickedFile {
  id: string
  name: string
  sizeBytes: number
  mimeType: string | null
  webUrl: string
}

type Source = 'drive' | 'recent' | 'shared'

/**
 * The file picker another Blue product opens in a popup (`/picker?origin=<its origin>&multiple=1`). What is chosen goes back to the opener
 * with postMessage, only to an origin the server allows (`GET /picker/origins`); the page is never framed (frame-ancestors 'self').
 */
export default function PickerPage() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const origin = (params.get('origin') ?? '').replace(/\/$/, '')
  const multiple = params.get('multiple') === '1'
  const drive = useAuthStore((s) => s.user?.personalWorkspaceId)
  const [source, setSource] = useState<Source>('drive')
  const [path, setPath] = useState<{ id: string | null; name: string }[]>([{ id: null, name: t('picker.root') }])
  const [chosen, setChosen] = useState<Map<string, DriveItem>>(new Map())
  const folder = path[path.length - 1].id

  const origins = useQuery({ queryKey: ['picker', 'origins'], queryFn: () => api.get<string[]>('/picker/origins').then((r) => r.data) })
  const allowed = !!origin && (origins.data ?? []).some((o) => o.toLowerCase() === origin.toLowerCase())
  const opener = typeof window !== 'undefined' ? window.opener as Window | null : null

  const items = useQuery({
    queryKey: ['picker', source, folder, drive],
    enabled: allowed && !!opener && (source !== 'drive' || !!drive),
    queryFn: async (): Promise<DriveItem[]> => {
      if (source === 'recent') return (await listRecent(50)).filter((i) => i.type === 'file')
      if (source === 'shared') return (await listSharedWithMe({ page: 1, pageSize: 100 })).items.map((s) => s.item).filter((i) => i.type === 'file')
      return (await listItems(drive!, { folderId: folder, page: 1, pageSize: 200, sort: 'name' })).items
    },
  })

  const send = (message: object) => {
    if (!opener || !allowed) return
    opener.postMessage(message, origin)
    window.close()
  }
  const pick = () => send({
    type: 'bluedrive.picker.picked',
    files: [...chosen.values()].map<PickedFile>((i) => ({
      id: i.id, name: i.name, sizeBytes: i.sizeBytes, mimeType: i.mimeType, webUrl: `${window.location.origin}/files/${i.id}`,
    })),
  })
  const cancel = () => send({ type: 'bluedrive.picker.cancelled' })

  // Closing the window is a cancel too.
  useEffect(() => {
    if (!allowed || !opener) return
    const onUnload = () => { if (!opener.closed) opener.postMessage({ type: 'bluedrive.picker.cancelled' }, origin) }
    window.addEventListener('pagehide', onUnload)
    return () => window.removeEventListener('pagehide', onUnload)
  }, [allowed, opener, origin])

  const toggle = (item: DriveItem) => setChosen((prev) => {
    const next = new Map(multiple ? prev : [])
    if (prev.has(item.id)) next.delete(item.id)
    else next.set(item.id, item)
    return next
  })

  const rows = useMemo(() => items.data ?? [], [items.data])

  if (origins.isLoading) return <Flex justify="center" style={{ padding: 48 }}><Spin /></Flex>
  if (!allowed) return <Alert type="error" showIcon style={{ margin: 24 }} title={t('picker.originRefused')} />
  if (!opener) return <Alert type="warning" showIcon style={{ margin: 24 }} title={t('picker.noOpener')} />

  return (
    <Flex vertical style={{ height: '100vh', padding: 16 }} gap={8}>
      <Typography.Title level={4} style={{ margin: 0 }}>{t('picker.title')}</Typography.Title>
      <Tabs
        activeKey={source}
        onChange={(k) => setSource(k as Source)}
        items={[
          { key: 'drive', label: t('picker.myDrive') },
          { key: 'recent', label: t('picker.recent') },
          { key: 'shared', label: t('picker.shared') },
        ]}
      />
      {source === 'drive' && (
        <Breadcrumb
          items={path.map((p, i) => ({
            key: p.id ?? 'root',
            title: i < path.length - 1 ? <Button type="link" size="small" onClick={() => setPath(path.slice(0, i + 1))}>{p.name}</Button> : p.name,
          }))}
        />
      )}
      <div style={{ flex: 1, overflow: 'auto' }}>
        {items.isLoading ? <Flex justify="center" style={{ padding: 24 }}><Spin /></Flex> : (
          <SimpleList
            dataSource={rows}
            locale={{ emptyText: t('picker.empty') }}
            renderItem={(item: DriveItem) => item.type === 'folder'
              ? (
                  <Button type="text" block style={{ justifyContent: 'flex-start' }} icon={<FolderOutlined />}
                    onClick={() => setPath([...path, { id: item.id, name: item.name }])}>
                    {item.name}
                  </Button>
                )
              : (
                  <Checkbox checked={chosen.has(item.id)} onChange={() => toggle(item)} style={{ padding: '4px 8px' }}>
                    <FileOutlined /> {item.name} <Typography.Text type="secondary">{formatBytes(item.sizeBytes)}</Typography.Text>
                  </Checkbox>
                )}
          />
        )}
      </div>
      <Flex justify="end" gap={8}>
        <Button onClick={cancel}>{t('picker.cancel')}</Button>
        <Button type="primary" disabled={chosen.size === 0} onClick={pick}>
          {chosen.size > 1 ? t('picker.selectCount', { count: chosen.size }) : t('picker.select')}
        </Button>
      </Flex>
    </Flex>
  )
}
