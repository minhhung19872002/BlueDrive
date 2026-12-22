/** A PDF of scanned pages: each page is its JPEG as the scanner made it, not compressed again. No native module, so it is tested with node. */

const LONG_SIDE = 842; // A4, in points
const latin1 = (s: string) => Uint8Array.from(s, (c) => c.charCodeAt(0));

export interface JpegInfo {
  width: number;
  height: number;
  /** 1 = grey, 3 = colour. */
  components: number;
  /** Clockwise turn (degrees) that shows the picture upright, from its EXIF orientation. */
  rotate: 0 | 90 | 180 | 270;
}

function exifRotation(b: Uint8Array, at: number, end: number): JpegInfo['rotate'] {
  if (String.fromCharCode(...b.subarray(at, at + 4)) !== 'Exif') return 0;
  const tiff = at + 6;
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  const little = b[tiff] === 0x49;
  const ifd = tiff + view.getUint32(tiff + 4, little);
  if (ifd + 2 > end) return 0;
  const count = view.getUint16(ifd, little);
  for (let i = 0, e = ifd + 2; i < count && e + 12 <= end; i++, e += 12) {
    if (view.getUint16(e, little) === 0x0112) return ({ 3: 180, 6: 90, 8: 270 } as const)[view.getUint16(e + 8, little) as 3 | 6 | 8] ?? 0;
  }
  return 0;
}

/** Size, colours and orientation from the header of a JPEG. */
export function readJpeg(b: Uint8Array): JpegInfo {
  if (b[0] !== 0xff || b[1] !== 0xd8) throw new Error('Not a JPEG');
  let rotate: JpegInfo['rotate'] = 0;
  for (let i = 2; i + 9 < b.length; ) {
    if (b[i] !== 0xff) break;
    const marker = b[i + 1];
    if (marker === 0xff) {
      i++; // padding
      continue;
    }
    const length = (b[i + 2] << 8) | b[i + 3];
    if (marker === 0xe1 && length > 16) rotate = exifRotation(b, i + 4, Math.min(b.length, i + 2 + length)) || rotate;
    // Start of frame, except DHT (C4), JPG (C8) and DAC (CC).
    if (marker >= 0xc0 && marker <= 0xcf && marker !== 0xc4 && marker !== 0xc8 && marker !== 0xcc) {
      const info = { height: (b[i + 5] << 8) | b[i + 6], width: (b[i + 7] << 8) | b[i + 8], components: b[i + 9], rotate };
      if (!info.width || !info.height || (info.components !== 1 && info.components !== 3)) break;
      return info;
    }
    i += 2 + length;
  }
  throw new Error('Unreadable JPEG');
}

/** Writes the PDF piece by piece: one page at a time is in memory, however many there are. */
export function writeScanPdf(pageCount: number, readPage: (index: number) => Uint8Array, write: (bytes: Uint8Array) => void) {
  const offsets: number[] = [];
  let position = 0;
  const put = (part: string | Uint8Array) => {
    const bytes = typeof part === 'string' ? latin1(part) : part;
    write(bytes);
    position += bytes.length;
  };
  const object = (id: number, ...parts: (string | Uint8Array)[]) => {
    offsets[id] = position;
    put(`${id} 0 obj\n`);
    parts.forEach(put);
    put('\nendobj\n');
  };
  const pageId = (i: number) => 3 + i * 3;

  put('%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n');
  object(1, '<< /Type /Catalog /Pages 2 0 R >>');
  object(2, `<< /Type /Pages /Count ${pageCount} /Kids [${Array.from({ length: pageCount }, (_, i) => `${pageId(i)} 0 R`).join(' ')}] >>`);
  for (let i = 0; i < pageCount; i++) {
    const jpeg = readPage(i);
    const { width, height, components, rotate } = readJpeg(jpeg);
    const scale = LONG_SIDE / Math.max(width, height);
    const [w, h] = [(width * scale).toFixed(2), (height * scale).toFixed(2)];
    const id = pageId(i);
    const draw = `q ${w} 0 0 ${h} 0 0 cm /P Do Q`;
    object(id, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${w} ${h}] /Rotate ${rotate} /Resources << /XObject << /P ${id + 2} 0 R >> >> /Contents ${id + 1} 0 R >>`);
    object(id + 1, `<< /Length ${draw.length} >>\nstream\n${draw}\nendstream`);
    object(id + 2, `<< /Type /XObject /Subtype /Image /Width ${width} /Height ${height} /ColorSpace /${components === 1 ? 'DeviceGray' : 'DeviceRGB'} /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.length} >>\nstream\n`, jpeg, '\nendstream');
  }
  const xref = position;
  const size = offsets.length;
  put(`xref\n0 ${size}\n0000000000 65535 f \n${offsets.slice(1).map((o) => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}`);
  put(`trailer\n<< /Size ${size} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`);
}

/** "Scan 2026-12-22 21.05": no characters a file name may not have. */
export function scanName(word: string, at: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${word} ${at.getFullYear()}-${p(at.getMonth() + 1)}-${p(at.getDate())} ${p(at.getHours())}.${p(at.getMinutes())}`;
}
