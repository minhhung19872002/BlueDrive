import type { GridBox, WebPart } from '@/api/pages'

/*
 * The flexible section (SP-065): web parts stand anywhere on a grid of 12 columns. Same rules as the server's FlexibleSection.Arrange:
 * a web part in the way goes below, one without a place goes to the end.
 */
export const GRID_COLUMNS = 12
/** Height of a row and the gaps around it, in pixels (.bs-flex-grid in pages.css). */
export const ROW_HEIGHT = 24
export const ROW_GAP = 8
export const COLUMN_GAP = 16
export const DEFAULT_SIZE = { w: 6, h: 6 }
const MAX_HEIGHT = 200

export type Placed = { wp: WebPart; grid: GridBox }

const hits = (a: GridBox, b: GridBox) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h
const clamp = (v: number, min: number, max: number) => Math.min(max, Math.max(min, Math.round(v)))

/** A box that fits the grid. */
export function fit(g: GridBox): GridBox {
  const w = clamp(g.w, 1, GRID_COLUMNS)
  return { x: clamp(g.x, 0, GRID_COLUMNS - w), y: Math.max(0, Math.round(g.y)), w, h: clamp(g.h, 1, MAX_HEIGHT) }
}

/** Every web part with its own place, in reading order. `first` (the one being moved) keeps its place; the others make room. */
export function arrange(webParts: WebPart[], first?: { id: string; grid: GridBox }): Placed[] {
  const placed: Placed[] = []
  const boxes = webParts.map((wp, i) => ({ wp, i, grid: wp.id === first?.id ? first.grid : wp.grid }))
  const known = boxes.filter((b): b is typeof b & { grid: GridBox } => !!b.grid).map((b) => ({ ...b, grid: fit(b.grid) }))
  known.sort((a, b) => Number(b.wp.id === first?.id) - Number(a.wp.id === first?.id) || a.grid.y - b.grid.y || a.grid.x - b.grid.x || a.i - b.i)
  for (const { wp, grid } of known) {
    let box = grid
    for (;;) {
      const inWay = placed.filter((p) => hits(p.grid, box))
      if (inWay.length === 0) break
      box = { ...box, y: Math.max(...inWay.map((p) => p.grid.y + p.grid.h)) }
    }
    placed.push({ wp, grid: box })
  }
  for (const { wp, grid } of boxes) if (!grid) placed.push({ wp, grid: { x: 0, y: bottom(placed), ...DEFAULT_SIZE } })
  return placed.sort((a, b) => a.grid.y - b.grid.y || a.grid.x - b.grid.x)
}

const bottom = (placed: Placed[]) => Math.max(0, ...placed.map((p) => p.grid.y + p.grid.h))

/** The first free place for a new web part, reading from the top. */
export function freePlace(webParts: WebPart[], size = DEFAULT_SIZE): GridBox {
  const placed = arrange(webParts)
  for (let y = 0; y < bottom(placed); y++)
    for (let x = 0; x + size.w <= GRID_COLUMNS; x++) {
      const box = { x, y, ...size }
      if (!placed.some((p) => hits(p.grid, box))) return box
    }
  return { x: 0, y: bottom(placed), ...size }
}

/** Places for the web parts of a section of columns that becomes flexible: each column keeps its share of the width. */
export function fromColumns(columns: { webParts: WebPart[] }[], shares: number[]): Map<string, GridBox> {
  const places = new Map<string, GridBox>()
  let x = 0
  columns.forEach((c, i) => {
    c.webParts.forEach((wp, n) => places.set(wp.id, { x, y: n * DEFAULT_SIZE.h, w: shares[i]!, h: DEFAULT_SIZE.h }))
    x += shares[i]!
  })
  return places
}

export type Direction = 'up' | 'down' | 'left' | 'right'

/** One step with the keyboard or the arrows. Up and down pass the web parts in the way (a step of one row would push them along for ever). */
export function step(webParts: WebPart[], id: string, dir: Direction): Placed[] {
  const placed = arrange(webParts)
  const me = placed.find((p) => p.wp.id === id)
  if (!me) return placed
  const others = placed.filter((p) => p !== me)
  const box = fit({ ...me.grid, x: me.grid.x + (dir === 'left' ? -1 : dir === 'right' ? 1 : 0), y: me.grid.y + (dir === 'up' ? -1 : dir === 'down' ? 1 : 0) })
  if (dir === 'up') box.y = Math.min(box.y, ...others.filter((o) => hits(o.grid, box)).map((o) => o.grid.y))
  if (dir === 'down')
    for (let inWay = others.filter((o) => hits(o.grid, box)); inWay.length > 0; inWay = others.filter((o) => hits(o.grid, box)))
      box.y = Math.max(...inWay.map((o) => o.grid.y + o.grid.h))
  return arrange(webParts, { id, grid: box })
}

export const gridStyle = (g: GridBox) => ({ gridColumn: `${g.x + 1} / span ${g.w}`, gridRow: `${g.y + 1} / span ${g.h}` })
