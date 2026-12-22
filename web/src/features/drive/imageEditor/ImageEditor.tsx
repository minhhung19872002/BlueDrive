import { useEffect, useRef, useState } from 'react'
import { App, Button, Modal, Result, Segmented, Select, Slider, Space, Spin } from 'antd'
import { RotateLeftOutlined, RotateRightOutlined, SwapOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getDownloadUrl } from '@/api/drive'
import { getErrorMessage } from '@/api/errors'
import { useUploadStore } from '@/stores/uploads'
import type { FileDetail } from '@/types/drive'
import CropFrame from './CropFrame'
import { cropOfShape, drawEdited, editedMime, FILTERS, isChanged, mirror, NO_EDITS, renderEdited, turnedSize, turnLeft, turnRight, type FilterName, type ImageEdits } from './imageEdit'

/** Longest side of the preview: every slider move redraws it. */
const PREVIEW = 1400
const SHAPES = { free: null, square: 1, '4:3': 4 / 3, '3:4': 3 / 4, '16:9': 16 / 9 } as const
type Shape = keyof typeof SHAPES

/** The picture as it is stored, upright as its camera data says. */
async function loadPicture(fileId: string) {
  const { url } = await getDownloadUrl(fileId, true)
  const response = await fetch(url)
  if (!response.ok) throw new Error(`HTTP ${response.status}`)
  const blob = await response.blob()
  return { blob, image: await createImageBitmap(blob, { imageOrientation: 'from-image' }) }
}

/** OD-136: turn, mirror, crop and colour a picture; saved as a new version, or as a copy next to it. */
export default function ImageEditor({ file, onClose }: { file: FileDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const version = file.versions.find((v) => v.isCurrent)?.id
  const picture = useQuery({ queryKey: ['image-editor', file.id, version], queryFn: () => loadPicture(file.id), gcTime: 0, staleTime: Infinity, retry: 1 })
  const [edits, setEdits] = useState<ImageEdits>(NO_EDITS)
  const [shape, setShape] = useState<Shape>('free')
  const [saving, setSaving] = useState(false)
  const canvas = useRef<HTMLCanvasElement>(null)
  const image = picture.data?.image

  const { turns, mirrored, brightness, contrast, saturation, filter } = edits
  useEffect(() => {
    if (!image || !canvas.current) return
    const scale = Math.min(1, PREVIEW / Math.max(image.width, image.height))
    drawEdited(canvas.current, image, { ...NO_EDITS, turns, mirrored, brightness, contrast, saturation, filter }, scale, false)
  }, [image, turns, mirrored, brightness, contrast, saturation, filter])

  const size = image ? turnedSize(image.width, image.height, turns) : { width: 1, height: 1 }
  const ratio = SHAPES[shape]
  const pickShape = (next: Shape) => {
    setShape(next)
    setEdits((e) => ({ ...e, crop: cropOfShape(SHAPES[next], size.width, size.height) }))
  }
  // A turn swaps width and height: a fixed shape would no longer be the one chosen.
  const turn = (how: (e: ImageEdits) => ImageEdits) => {
    setEdits(how)
    if (shape !== 'square') setShape('free')
  }

  const changed = isChanged(edits)
  const close = () => {
    if (!changed) return onClose()
    modal.confirm({ title: t('imageEditor.discardTitle'), okText: t('imageEditor.discard'), okButtonProps: { danger: true }, cancelText: t('common.cancel'), onOk: onClose })
  }

  const save = async (copy: boolean) => {
    const mime = editedMime(file.extension)
    if (!picture.data || !mime) return
    setSaving(true)
    try {
      const dot = file.name.lastIndexOf('.')
      const name = copy ? `${file.name.slice(0, dot)} (${t('imageEditor.copySuffix')})${file.name.slice(dot)}` : file.name
      const edited = await renderEdited(picture.data.image, picture.data.blob, edits, name, mime)
      useUploadStore
        .getState()
        .enqueue([{ file: edited, relativePath: null }], { workspaceId: file.workspaceId, folderId: file.folderId }, copy ? {} : { targetFileId: file.id, changeNote: t('imageEditor.changeNote') })
      onClose()
    } catch {
      void message.error(t('imageEditor.saveFailed'))
      setSaving(false)
    }
  }

  const slider = (key: 'brightness' | 'contrast' | 'saturation') => (
    <label key={key} className="bd-image-edit-slider">
      <span>{t(`imageEditor.${key}`)}</span>
      <Slider min={-100} max={100} value={edits[key]} onChange={(v) => setEdits((e) => ({ ...e, [key]: v }))} ariaLabelForHandle={t(`imageEditor.${key}`)} />
    </label>
  )

  return (
    <Modal
      open
      title={t('imageEditor.title', { name: file.name })}
      width="min(1200px, calc(100vw - 32px))"
      style={{ top: 16 }}
      onCancel={close}
      mask={{ closable: false }}
      footer={
        <Space wrap style={{ justifyContent: 'flex-end' }}>
          <Button disabled={!changed || saving} onClick={() => { setEdits(NO_EDITS); setShape('free') }}>
            {t('imageEditor.reset')}
          </Button>
          <Button disabled={!changed || saving} onClick={() => void save(true)}>
            {t('imageEditor.saveCopy')}
          </Button>
          <Button type="primary" disabled={!changed} loading={saving} onClick={() => void save(false)}>
            {t('imageEditor.save')}
          </Button>
        </Space>
      }
    >
      {picture.isError ? (
        <Result status="warning" subTitle={getErrorMessage(picture.error)} />
      ) : (
        <div className="bd-image-edit">
          <div className="bd-image-edit-stage">
            {!image && <Spin />}
            <div className="bd-image-edit-picture" hidden={!image}>
              <canvas ref={canvas} role="img" aria-label={file.name} />
              <CropFrame crop={edits.crop} shape={ratio === null ? null : (ratio * size.height) / size.width} onChange={(crop) => setEdits((e) => ({ ...e, crop }))} />
            </div>
          </div>
          <div className="bd-image-edit-tools">
            <Space wrap>
              <Button icon={<RotateLeftOutlined />} onClick={() => turn(turnLeft)} aria-label={t('viewer.rotateLeft')} title={t('viewer.rotateLeft')} />
              <Button icon={<RotateRightOutlined />} onClick={() => turn(turnRight)} aria-label={t('viewer.rotateRight')} title={t('viewer.rotateRight')} />
              <Button icon={<SwapOutlined />} onClick={() => setEdits(mirror)}>
                {t('imageEditor.mirror')}
              </Button>
            </Space>
            <div>
              <div className="bd-image-edit-label">{t('imageEditor.shape')}</div>
              <Segmented<Shape>
                size="small"
                value={shape}
                onChange={pickShape}
                options={(Object.keys(SHAPES) as Shape[]).map((s) => ({ value: s, label: s === 'free' || s === 'square' ? t(`imageEditor.shapes.${s}`) : s }))}
              />
            </div>
            <label>
              <div className="bd-image-edit-label">{t('imageEditor.filter')}</div>
              <Select<FilterName>
                aria-label={t('imageEditor.filter')}
                style={{ width: '100%' }}
                value={filter}
                onChange={(v) => setEdits((e) => ({ ...e, filter: v }))}
                options={FILTERS.map((f) => ({ value: f, label: t(`imageEditor.filters.${f}`) }))}
              />
            </label>
            {(['brightness', 'contrast', 'saturation'] as const).map(slider)}
          </div>
        </div>
      )}
    </Modal>
  )
}
