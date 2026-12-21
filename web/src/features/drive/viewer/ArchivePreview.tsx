import { useMemo, type ReactNode } from 'react'
import { Alert, ConfigProvider, Result, Spin, Table, Typography, theme as antdTheme } from 'antd'
import { useTranslation } from 'react-i18next'
import { useQuery } from '@tanstack/react-query'
import { getArchiveEntries, type ArchiveEntry } from '@/api/drive'
import { getErrorMessage } from '@/api/errors'
import { extensionOf, formatBytes, formatDateTime } from '@/utils/format'
import FileTypeIcon from '../components/FileTypeIcon'

interface Node {
  key: string
  name: string
  isFolder: boolean
  sizeBytes: number
  modifiedAt: string | null
  children?: Node[]
}

/** Builds the folder tree of an archive from its entry paths; folders without an entry of their own are added, sizes summed. */
function archiveTree(entries: ArchiveEntry[]): Node[] {
  const root: Node = { key: '', name: '', isFolder: true, sizeBytes: 0, modifiedAt: null, children: [] }
  const folders = new Map<string, Node>([['', root]])
  const folderOf = (path: string): Node => {
    const known = folders.get(path)
    if (known) return known
    const cut = path.lastIndexOf('/')
    const parent = folderOf(cut < 0 ? '' : path.slice(0, cut))
    const node: Node = { key: `${path}/`, name: path.slice(cut + 1), isFolder: true, sizeBytes: 0, modifiedAt: null, children: [] }
    parent.children!.push(node)
    folders.set(path, node)
    return node
  }
  for (const e of entries) {
    const path = e.path.replace(/\\/g, '/').replace(/\/+$/, '')
    if (!path) continue
    if (e.isFolder) {
      folderOf(path).modifiedAt = e.modifiedAt
      continue
    }
    const cut = path.lastIndexOf('/')
    const parent = folderOf(cut < 0 ? '' : path.slice(0, cut))
    parent.children!.push({ key: path, name: path.slice(cut + 1), isFolder: false, sizeBytes: e.sizeBytes, modifiedAt: e.modifiedAt })
  }
  const finish = (n: Node): number => {
    if (!n.children) return n.sizeBytes
    n.children.sort((a, b) => Number(b.isFolder) - Number(a.isFolder) || a.name.localeCompare(b.name))
    n.sizeBytes = n.children.reduce((sum, c) => sum + finish(c), 0)
    if (n.children.length === 0) delete n.children
    return n.sizeBytes
  }
  finish(root)
  return root.children ?? []
}

/** OD-126: the viewer's stage for a .zip — the files inside as a folder tree, with the download actions under it. */
export default function ArchivePreview({ fileId, versionId, actions }: { fileId: string; versionId?: string; actions: ReactNode }) {
  const { t } = useTranslation()
  const listing = useQuery({ queryKey: ['archive', fileId, versionId], queryFn: () => getArchiveEntries(fileId), staleTime: 5 * 60_000 })
  const tree = useMemo(() => archiveTree(listing.data?.entries ?? []), [listing.data])

  if (listing.isPending) return <Spin />
  if (listing.isError) return <Result status="warning" title={t('viewer.archiveFailed')} subTitle={getErrorMessage(listing.error)} extra={actions} />
  const files = listing.data.entries.filter((e) => !e.isFolder).length

  // The viewer's stage is dark in both schemes, like its bar.
  return (
    <ConfigProvider theme={{ algorithm: antdTheme.darkAlgorithm }}>
    <div className="bd-viewer-archive">
      <span className="bd-viewer-archive-summary">
        {t('viewer.archiveSummary', { count: files, size: formatBytes(listing.data.entries.reduce((sum, e) => sum + e.sizeBytes, 0)) })}
      </span>
      {listing.data.truncated && <Alert type="info" showIcon title={t('viewer.archiveTruncated', { shown: listing.data.entries.length.toLocaleString(), total: listing.data.total.toLocaleString() })} />}
      <Table<Node>
        size="small"
        rowKey="key"
        dataSource={tree}
        pagination={false}
        scroll={{ x: 'max-content' }}
        locale={{ emptyText: t('viewer.archiveEmpty') }}
        expandable={{ defaultExpandedRowKeys: tree.length === 1 && tree[0].isFolder ? [tree[0].key] : [] }}
        columns={[
          {
            title: t('viewer.archiveName'),
            dataIndex: 'name',
            render: (_, n) => (
              <span className="bd-viewer-archive-name">
                <FileTypeIcon type={n.isFolder ? 'folder' : 'file'} extension={n.isFolder ? null : extensionOf(n.name)} size={16} />
                <Typography.Text ellipsis title={n.name}>
                  {n.name}
                </Typography.Text>
              </span>
            ),
          },
          { title: t('viewer.archiveSize'), dataIndex: 'sizeBytes', align: 'right', width: 110, render: (v: number) => formatBytes(v) },
          { title: t('viewer.archiveModified'), dataIndex: 'modifiedAt', width: 170, render: (v: string | null) => (v ? formatDateTime(v) : '') },
        ]}
      />
      <div className="bd-viewer-archive-actions">{actions}</div>
    </div>
    </ConfigProvider>
  )
}
