import { useState } from 'react'
import { Alert, App, Button, Empty, Input, Modal, Spin, Tabs, Typography } from 'antd'
import { PictureOutlined } from '@ant-design/icons'
import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { uploadSmallFile } from '@/api/comments'
import { orgAssets } from '@/api/siteAdmin'
import { searchWebImages, webImageContent, webImagesStatus, webImageThumbnail, type WebImage } from '@/api/webImages'
import { STOCK_IMAGES, stockImageUrl, type StockImage } from './stockImages'

type Target = { spaceId: string; assetsLibraryId?: string | null }

/** SP-092: the picture is chosen from those of BlueDrive, the web or the organisation. A picture from outside the site is copied into it. */
export function ImagePickerButton({ site, onPick, disabled }: { site: Target; onPick: (fileId: string) => void; disabled?: boolean }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button icon={<PictureOutlined />} disabled={disabled} onClick={() => setOpen(true)}>
        {t('sites.picker.choose')}
      </Button>
      <Modal open={open} title={t('sites.picker.title')} footer={null} onCancel={() => setOpen(false)} width={760} destroyOnHidden>
        <Picker
          site={site}
          onPick={(id) => {
            onPick(id)
            setOpen(false)
          }}
        />
      </Modal>
    </>
  )
}

function Picker({ site, onPick }: { site: Target; onPick: (fileId: string) => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [copying, setCopying] = useState(false)
  const web = useQuery({ queryKey: ['web-images', 'status'], queryFn: webImagesStatus, staleTime: 300_000 })

  const copy = async (load: () => Promise<Blob>, name: string) => {
    setCopying(true)
    try {
      const blob = await load()
      const extension = blob.type === 'image/png' ? 'png' : blob.type === 'image/webp' ? 'webp' : 'jpg'
      const file = new File([blob], `${name}.${extension}`, { type: blob.type })
      onPick((await uploadSmallFile(file, site.spaceId, site.assetsLibraryId ?? null)).fileId)
    } catch (e) {
      message.error(getErrorMessage(e))
    } finally {
      setCopying(false)
    }
  }

  return (
    <Spin spinning={copying} description={t('sites.picker.copying')}>
      <Tabs
        items={[
          { key: 'stock', label: t('sites.picker.stock'), children: <StockTab onPick={(n) => void copy(() => stockBlob(n), t(`sites.picker.stockNames.${n}`))} /> },
          ...(web.data?.enabled
            ? [{ key: 'web', label: t('sites.picker.web'), children: <WebTab onPick={(i) => void copy(() => webImageContent(i.id), fileName(i.title))} /> }]
            : []),
          { key: 'assets', label: t('siteAdmin.tabs.assets'), children: <AssetsTab onPick={onPick} /> },
        ]}
      />
    </Spin>
  )
}

async function stockBlob(name: StockImage) {
  const response = await fetch(stockImageUrl(name))
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`)
  return new Blob([await response.arrayBuffer()], { type: 'image/webp' })
}

/** A title from the web as a file name every system takes. */
const fileName = (title: string) =>
  title.replace(/[\\/:*?"<>|\p{Cc}]+/gu, ' ').replace(/\s+/g, ' ').trim().slice(0, 80).replace(/[. ]+$/, '') || 'image'

function StockTab({ onPick }: { onPick: (name: StockImage) => void }) {
  const { t } = useTranslation()
  return (
    <div className="bs-asset-grid bs-picker-scroll">
      {STOCK_IMAGES.map((name) => (
        <button type="button" key={name} className="bs-asset" onClick={() => onPick(name)}>
          <img src={stockImageUrl(name, true)} alt="" loading="lazy" />
          <span className="bs-asset-name">{t(`sites.picker.stockNames.${name}`)}</span>
        </button>
      ))}
    </div>
  )
}

function WebTab({ onPick }: { onPick: (image: WebImage) => void }) {
  const { t } = useTranslation()
  const [text, setText] = useState('')
  const found = useInfiniteQuery({
    queryKey: ['web-images', 'search', text],
    queryFn: ({ pageParam }) => searchWebImages(text, pageParam),
    initialPageParam: 0,
    getNextPageParam: (last) => last.next ?? undefined,
    enabled: text !== '',
    retry: false,
    staleTime: 300_000,
  })
  const images = found.data?.pages.flatMap((p) => p.items) ?? []
  return (
    <>
      <Input.Search
        allowClear
        maxLength={100}
        aria-label={t('sites.picker.webSearch')}
        placeholder={t('sites.picker.webSearch')}
        onSearch={(v) => setText(v.trim())}
        loading={found.isFetching}
        style={{ marginBottom: 8 }}
      />
      <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
        {t('sites.picker.webHint')}
      </Typography.Paragraph>
      {found.isError && <Alert type="warning" showIcon title={getErrorMessage(found.error)} style={{ marginBottom: 8 }} />}
      {found.isSuccess && images.length === 0 && <Empty description={t('sites.picker.nothing')} />}
      <div className="bs-picker-scroll">
        <div className="bs-asset-grid">
          {images.map((i) => (
            <button type="button" key={i.id} className="bs-asset" title={[i.title, i.creator, i.license].filter(Boolean).join(' · ')} onClick={() => onPick(i)}>
              <img src={webImageThumbnail(i)} alt="" loading="lazy" />
              <span className="bs-asset-name">{i.title}</span>
            </button>
          ))}
        </div>
        {found.hasNextPage && (
          <Button block type="link" loading={found.isFetchingNextPage} onClick={() => void found.fetchNextPage()}>
            {t('sites.picker.more')}
          </Button>
        )}
      </div>
    </>
  )
}

/** Approved images of the organisation asset libraries (spec 7.3), trimmed to what the author may read. */
function AssetsTab({ onPick }: { onPick: (fileId: string) => void }) {
  const { t } = useTranslation()
  const [query, setQuery] = useState('')
  const assets = useQuery({ queryKey: ['org-assets', 'images', query], queryFn: () => orgAssets('images', query || undefined) })
  return (
    <>
      <Input.Search allowClear aria-label={t('siteAdmin.assetName')} placeholder={t('siteAdmin.assetName')} onSearch={setQuery} style={{ marginBottom: 12 }} />
      {assets.data && assets.data.length === 0 && <Empty description={t('pages.pane.noOrgAssets')} />}
      <div className="bs-asset-grid bs-picker-scroll">
        {(assets.data ?? []).map((a) => (
          <button type="button" key={a.id} className="bs-asset" onClick={() => onPick(a.id)}>
            {a.thumbnailUrl ? <img src={a.thumbnailUrl} alt="" /> : <span className="bs-asset-noimg" />}
            <span className="bs-asset-name">{a.name}</span>
          </button>
        ))}
      </div>
    </>
  )
}
