/**
 * Carries the camera data (EXIF) of a JPEG over to its edited copy, which the browser writes without any: the date taken keeps the photo in
 * its place in the timeline. The turn is already in the pixels, so the orientation becomes "upright"; the small preview pictures inside the
 * EXIF are blanked — they would still show what was cropped away.
 */

const APP1 = 0xffe1
const ORIENTATION = 0x0112
const EXIF_IFD = 0x8769
const MAKER_NOTE = 0x927c
const THUMBNAIL_OFFSET = 0x0201
const THUMBNAIL_LENGTH = 0x0202
/** Bytes of one value, by TIFF type. */
const TYPE_SIZE = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8]

/** The first EXIF segment, marker included; null when the picture has none. */
function exifSegment(jpeg: ArrayBuffer): Uint8Array<ArrayBuffer> | null {
  const view = new DataView(jpeg)
  if (view.byteLength < 4 || view.getUint16(0) !== 0xffd8) return null
  for (let at = 2; at + 10 <= view.byteLength; ) {
    const marker = view.getUint16(at)
    // Anything but a header segment: the picture itself begins.
    if (marker < 0xffe0 && marker !== 0xffdb && marker !== 0xffc4) return null
    const length = view.getUint16(at + 2)
    if (marker === APP1 && view.getUint32(at + 4) === 0x45786966) return new Uint8Array(jpeg.slice(at, at + 2 + length))
    at += 2 + length
  }
  return null
}

function clean(segment: Uint8Array<ArrayBuffer>) {
  // Marker (2), length (2), "Exif\0\0" (6), then the TIFF block all offsets count from.
  const tiff = new DataView(segment.buffer, 10)
  const little = tiff.getUint16(0) === 0x4949
  const u16 = (at: number) => tiff.getUint16(at, little)
  const u32 = (at: number) => tiff.getUint32(at, little)
  const blank = (at: number, length: number) => segment.fill(0, 10 + at, 10 + at + length)

  /** Calls back with each entry of a directory; returns where the pointer to the next directory is. */
  const directory = (at: number, each: (tag: number, entry: number) => void) => {
    const count = u16(at)
    for (let i = 0; i < count; i++) each(u16(at + 2 + i * 12), at + 2 + i * 12)
    return at + 2 + count * 12
  }

  let exif = 0
  const next = directory(u32(4), (tag, entry) => {
    if (tag === ORIENTATION) tiff.setUint16(entry + 8, 1, little)
    if (tag === EXIF_IFD) exif = u32(entry + 8)
  })
  if (exif)
    directory(exif, (tag, entry) => {
      const length = u32(entry + 4) * (TYPE_SIZE[u16(entry + 2)] ?? 1)
      if (tag === MAKER_NOTE && length > 4) blank(u32(entry + 8), length)
    })
  const thumbnail = u32(next)
  if (!thumbnail) return
  let [offset, length] = [0, 0]
  directory(thumbnail, (tag, entry) => {
    if (tag === THUMBNAIL_OFFSET) offset = u32(entry + 8)
    if (tag === THUMBNAIL_LENGTH) length = u32(entry + 8)
  })
  if (offset && length) blank(offset, length)
  tiff.setUint32(next, 0, little)
}

/** The parts of the edited JPEG with the original's EXIF in front; without readable EXIF, the edited JPEG as it is. */
export function withExifOf(original: ArrayBuffer, edited: ArrayBuffer): BlobPart[] {
  try {
    const segment = exifSegment(original)
    if (!segment) return [edited]
    clean(segment)
    return [edited.slice(0, 2), segment, edited.slice(2)]
  } catch {
    // Damaged EXIF (offsets outside the block): the picture matters more.
    return [edited]
  }
}
