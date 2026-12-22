import { useRef, type KeyboardEvent, type PointerEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { moveCrop, resizeCrop, type Corner, type CropRect } from './imageEdit'

const CORNERS: Corner[] = ['nw', 'ne', 'sw', 'se']
const KEY_STEP = 0.02
const ARROWS: Record<string, [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }

interface CropFrameProps {
  crop: CropRect
  /** w / h of the crop in fractions of the picture, when the shape is fixed. */
  shape: number | null
  onChange: (crop: CropRect) => void
}

/** The crop frame over the picture: drag it or a corner, or use the arrow keys on either. */
export default function CropFrame({ crop, shape, onChange }: CropFrameProps) {
  const { t } = useTranslation()
  const area = useRef<HTMLDivElement>(null)
  const drag = useRef<{ x: number; y: number; from: CropRect; corner: Corner | null } | null>(null)

  const change = (from: CropRect, corner: Corner | null, dx: number, dy: number) =>
    onChange(corner ? resizeCrop(from, corner, dx, dy, shape) : moveCrop(from, dx, dy))

  /** The corner the pointer or the focus is on; null = the frame itself. */
  const cornerAt = (target: EventTarget) => ((target as HTMLElement).dataset.corner as Corner | undefined) ?? null

  const onPointerDown = (e: PointerEvent<HTMLElement>) => {
    e.currentTarget.setPointerCapture(e.pointerId)
    drag.current = { x: e.clientX, y: e.clientY, from: crop, corner: cornerAt(e.target) }
  }
  const onPointerMove = (e: PointerEvent<HTMLElement>) => {
    const d = drag.current
    const box = area.current?.getBoundingClientRect()
    if (d && box) change(d.from, d.corner, (e.clientX - d.x) / box.width, (e.clientY - d.y) / box.height)
  }
  const endDrag = () => {
    drag.current = null
  }
  const onKeyDown = (e: KeyboardEvent) => {
    const arrow = ARROWS[e.key]
    if (!arrow) return
    e.preventDefault()
    change(crop, cornerAt(e.target), arrow[0] * KEY_STEP, arrow[1] * KEY_STEP)
  }

  const pct = (v: number) => `${v * 100}%`
  return (
    <div ref={area} className="bd-crop-area">
      <div
        className="bd-crop-frame"
        role="group"
        tabIndex={0}
        aria-label={t('imageEditor.cropArea')}
        style={{ left: pct(crop.x), top: pct(crop.y), width: pct(crop.w), height: pct(crop.h) }}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={endDrag}
        onPointerCancel={endDrag}
        onKeyDown={onKeyDown}
      >
        {CORNERS.map((c) => (
          <button key={c} type="button" data-corner={c} className={`bd-crop-corner bd-crop-${c}`} aria-label={t(`imageEditor.corner.${c}`)} />
        ))}
      </div>
    </div>
  )
}
