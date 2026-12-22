import { useEffect, useMemo, useRef, useState, type PointerEvent, type ReactNode } from 'react'
import { HolderOutlined } from '@ant-design/icons'
import type { GridBox, WebPart } from '@/api/pages'
import { arrange, COLUMN_GAP, fit, GRID_COLUMNS, gridStyle, ROW_GAP, ROW_HEIGHT } from './flexGrid'

type Drag = { id: string; mode: 'move' | 'resize'; fromX: number; fromY: number; from: GridBox; cell: number; grid: GridBox }

/**
 * A flexible section in the editor (SP-065): web parts are dragged by their grip and resized by their corner, the others make room as it
 * happens. The mouse is one way only: the arrows of the web part's toolbar, Alt+arrows and the fields of its pane do the same.
 */
export default function FlexCanvas({ webParts, onPlace, children }: { webParts: WebPart[]; onPlace: (id: string, grid: GridBox) => void; children: (wp: WebPart) => ReactNode }) {
  const canvas = useRef<HTMLDivElement>(null)
  const [drag, setDrag] = useState<Drag | null>(null)
  // The elements keep their order while one is dragged; only their places change.
  const still = useMemo(() => arrange(webParts), [webParts])
  const places = useMemo(() => new Map((drag ? arrange(webParts, drag) : still).map((p) => [p.wp.id, p.grid])), [webParts, drag, still])
  const place = useRef(onPlace)
  useEffect(() => {
    place.current = onPlace
  })

  const start = (e: PointerEvent, id: string, mode: Drag['mode']) => {
    if (e.button !== 0 || !canvas.current) return
    e.preventDefault()
    const from = places.get(id)!
    const cell = (canvas.current.clientWidth + COLUMN_GAP) / GRID_COLUMNS
    setDrag({ id, mode, fromX: e.clientX, fromY: e.clientY, from, cell, grid: from })
  }

  const dragging = drag !== null
  const latest = useRef(drag)
  useEffect(() => {
    latest.current = drag
  })
  useEffect(() => {
    if (!dragging) return
    const move = (e: globalThis.PointerEvent) =>
      setDrag((d) => {
        if (!d) return d
        const dx = Math.round((e.clientX - d.fromX) / d.cell)
        const dy = Math.round((e.clientY - d.fromY) / (ROW_HEIGHT + ROW_GAP))
        const grid = fit(d.mode === 'move' ? { ...d.from, x: d.from.x + dx, y: d.from.y + dy } : { ...d.from, w: Math.min(d.from.w + dx, GRID_COLUMNS - d.from.x), h: d.from.h + dy })
        return grid.x === d.grid.x && grid.y === d.grid.y && grid.w === d.grid.w && grid.h === d.grid.h ? d : { ...d, grid }
      })
    const drop = () => {
      const d = latest.current
      setDrag(null)
      if (d && d.grid !== d.from) place.current(d.id, d.grid)
    }
    const cancel = () => setDrag(null)
    const escape = (e: globalThis.KeyboardEvent) => e.key === 'Escape' && cancel()
    window.addEventListener('pointermove', move)
    window.addEventListener('pointerup', drop)
    window.addEventListener('pointercancel', cancel)
    window.addEventListener('keydown', escape)
    return () => {
      window.removeEventListener('pointermove', move)
      window.removeEventListener('pointerup', drop)
      window.removeEventListener('pointercancel', cancel)
      window.removeEventListener('keydown', escape)
    }
  }, [dragging])

  return (
    <div ref={canvas} className={`bs-flex-grid bs-flex-edit ${drag ? 'bs-flex-dragging' : ''}`}>
      {still.map(({ wp }) => (
        <div key={wp.id} className={`bs-flex-item ${drag?.id === wp.id ? 'bs-flex-moving' : ''}`} style={gridStyle(places.get(wp.id)!)}>
          {children(wp)}
          <span className="bs-flex-grip" aria-hidden onPointerDown={(e) => start(e, wp.id, 'move')}>
            <HolderOutlined />
          </span>
          <span className="bs-flex-corner" aria-hidden onPointerDown={(e) => start(e, wp.id, 'resize')} />
        </div>
      ))}
    </div>
  )
}
