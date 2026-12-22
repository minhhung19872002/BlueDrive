/** The picture edits of the viewer's image editor (OD-136), applied in the browser: turn, mirror, crop, light and colour. */

/** Fractions (0–1) of the turned picture. */
export interface CropRect {
  x: number
  y: number
  w: number
  h: number
}

export const FILTERS = ['none', 'vivid', 'warm', 'cool', 'fade', 'mono', 'sepia'] as const
export type FilterName = (typeof FILTERS)[number]

export interface ImageEdits {
  /** Quarter turns to the right, after mirroring. */
  turns: number
  mirrored: boolean
  crop: CropRect
  /** −100…100. */
  brightness: number
  contrast: number
  saturation: number
  filter: FilterName
}

export const FULL: CropRect = { x: 0, y: 0, w: 1, h: 1 }
export const NO_EDITS: ImageEdits = { turns: 0, mirrored: false, crop: FULL, brightness: 0, contrast: 0, saturation: 0, filter: 'none' }

/** What the browser can write back in the same format. */
const EDITABLE_IMAGES: Record<string, string> = { jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', webp: 'image/webp' }

/** The type the edited copy is written in; undefined = this picture cannot be edited here. */
export const editedMime = (extension: string | null | undefined): string | undefined => EDITABLE_IMAGES[(extension ?? '').toLowerCase().replace(/^\./, '')]

export const isChanged = (e: ImageEdits) => JSON.stringify(e) !== JSON.stringify(NO_EDITS)

export function turnRight(e: ImageEdits): ImageEdits {
  const { x, y, w, h } = e.crop
  return { ...e, turns: (e.turns + 1) % 4, crop: { x: 1 - y - h, y: x, w: h, h: w } }
}

export function turnLeft(e: ImageEdits): ImageEdits {
  const { x, y, w, h } = e.crop
  return { ...e, turns: (e.turns + 3) % 4, crop: { x: y, y: 1 - x - w, w: h, h: w } }
}

/** Mirrors what is seen, left to right: before the turn, that is the opposite turn. */
export function mirror(e: ImageEdits): ImageEdits {
  return { ...e, mirrored: !e.mirrored, turns: (4 - e.turns) % 4, crop: { ...e.crop, x: 1 - e.crop.x - e.crop.w } }
}

/** Size of the whole turned picture. */
export const turnedSize = (width: number, height: number, turns: number) => (turns % 2 === 0 ? { width, height } : { width: height, height: width })

/** The largest centred crop of a shape (width / height in pixels); null = the whole picture. */
export function cropOfShape(ratio: number | null, width: number, height: number): CropRect {
  if (ratio === null) return FULL
  const own = width / height
  const w = own > ratio ? ratio / own : 1
  const h = own > ratio ? 1 : own / ratio
  return { x: (1 - w) / 2, y: (1 - h) / 2, w, h }
}

const MIN_CROP = 0.05
const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v))

export function moveCrop(c: CropRect, dx: number, dy: number): CropRect {
  return { ...c, x: clamp(c.x + dx, 0, 1 - c.w), y: clamp(c.y + dy, 0, 1 - c.h) }
}

export type Corner = 'nw' | 'ne' | 'sw' | 'se'

/** Drags one corner, the opposite one staying where it is. `shape`: w / h of the crop in fractions, when it is fixed. */
export function resizeCrop(c: CropRect, corner: Corner, dx: number, dy: number, shape: number | null): CropRect {
  const west = corner.endsWith('w')
  const north = corner.startsWith('n')
  const right = c.x + c.w
  const bottom = c.y + c.h
  const roomX = west ? right : 1 - c.x
  const roomY = north ? bottom : 1 - c.y
  let w = clamp(c.w + (west ? -dx : dx), MIN_CROP, roomX)
  let h = clamp(c.h + (north ? -dy : dy), MIN_CROP, roomY)
  if (shape !== null) {
    w = Math.min(w, roomY * shape)
    h = w / shape
  }
  return { x: west ? right - w : c.x, y: north ? bottom - h : c.y, w, h }
}

/** Three rows of [r, g, b, offset], offset in 0–255. */
type ColorMatrix = number[][]
const IDENTITY: ColorMatrix = [[1, 0, 0, 0], [0, 1, 0, 0], [0, 0, 1, 0]]

/** `b` after `a`. */
function then(a: ColorMatrix, b: ColorMatrix): ColorMatrix {
  return b.map((row) => [0, 1, 2, 3].map((i) => row[0] * a[0][i] + row[1] * a[1][i] + row[2] * a[2][i] + (i === 3 ? row[3] : 0)))
}

const scaled = (r: number, g: number, b: number, offset = 0): ColorMatrix => [[r, 0, 0, offset], [0, g, 0, offset], [0, 0, b, offset]]

function saturate(s: number): ColorMatrix {
  const [r, g, b] = [0.2126, 0.7152, 0.0722].map((l) => l * (1 - s))
  return [[r + s, g, b, 0], [r, g + s, b, 0], [r, g, b + s, 0]]
}

const contrast = (c: number) => scaled(c, c, c, 128 * (1 - c))

const FILTER_MATRIX: Record<FilterName, ColorMatrix> = {
  none: IDENTITY,
  vivid: then(saturate(1.35), contrast(1.1)),
  warm: scaled(1.08, 1.01, 0.9),
  cool: scaled(0.92, 1, 1.08),
  fade: then(saturate(0.75), scaled(0.85, 0.85, 0.85, 30)),
  mono: saturate(0),
  sepia: [[0.393, 0.769, 0.189, 0], [0.349, 0.686, 0.168, 0], [0.272, 0.534, 0.131, 0]],
}

export function colorMatrix(e: ImageEdits): ColorMatrix {
  let m = FILTER_MATRIX[e.filter]
  if (e.saturation !== 0) m = then(m, saturate(1 + e.saturation / 100))
  if (e.contrast !== 0) m = then(m, contrast(1 + e.contrast / 200))
  if (e.brightness !== 0) m = then(m, scaled(1, 1, 1, e.brightness * 0.8))
  return m
}

/** Rows handled at once, so that a large photo does not need a second copy of all its pixels. */
const STRIP = 512

function recolor(ctx: CanvasRenderingContext2D, m: ColorMatrix) {
  if (m === IDENTITY) return
  const { width, height } = ctx.canvas
  const [[rr, rg, rb, ro], [gr, gg, gb, go], [br, bg, bb, bo]] = m
  for (let top = 0; top < height; top += STRIP) {
    const pixels = ctx.getImageData(0, top, width, Math.min(STRIP, height - top))
    const d = pixels.data
    for (let i = 0; i < d.length; i += 4) {
      const r = d[i]
      const g = d[i + 1]
      const b = d[i + 2]
      // A Uint8ClampedArray keeps each value within 0–255.
      d[i] = rr * r + rg * g + rb * b + ro
      d[i + 1] = gr * r + gg * g + gb * b + go
      d[i + 2] = br * r + bg * g + bb * b + bo
    }
    ctx.putImageData(pixels, 0, top)
  }
}

/**
 * Draws the edited picture. `scale` 1 = full size; the crop is left out for the preview, where a frame shows it over the whole picture.
 */
export function drawEdited(canvas: HTMLCanvasElement, image: ImageBitmap, e: ImageEdits, scale: number, cropped: boolean) {
  const whole = turnedSize(image.width, image.height, e.turns)
  const crop = cropped ? e.crop : FULL
  canvas.width = Math.max(1, Math.round(whole.width * crop.w * scale))
  canvas.height = Math.max(1, Math.round(whole.height * crop.h * scale))
  const ctx = canvas.getContext('2d', { willReadFrequently: true })
  if (!ctx) throw new Error('canvas 2d')
  ctx.imageSmoothingQuality = 'high'
  ctx.setTransform(scale, 0, 0, scale, -crop.x * whole.width * scale, -crop.y * whole.height * scale)
  ctx.translate(whole.width / 2, whole.height / 2)
  ctx.rotate((e.turns * Math.PI) / 2)
  if (e.mirrored) ctx.scale(-1, 1)
  ctx.drawImage(image, -image.width / 2, -image.height / 2)
  ctx.setTransform(1, 0, 0, 1, 0, 0)
  recolor(ctx, colorMatrix(e))
}

/** The edited picture as a file of the same type; a JPEG keeps its camera data (date taken, place…). */
export async function renderEdited(image: ImageBitmap, original: Blob, e: ImageEdits, name: string, mime: string): Promise<File> {
  const canvas = document.createElement('canvas')
  drawEdited(canvas, image, e, 1, true)
  const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, mime, 0.92))
  if (!blob || blob.type !== mime) throw new Error('canvas encode')
  const { withExifOf } = await import('./jpegExif')
  const parts = mime === 'image/jpeg' ? withExifOf(await original.arrayBuffer(), await blob.arrayBuffer()) : [blob]
  return new File(parts, name, { type: mime })
}
