import assert from 'node:assert/strict';
import { test } from 'node:test';

import { readJpeg, scanName, writeScanPdf } from '../src/features/scanPdf.ts';

/** The header of a JPEG: EXIF orientation (optional), size and colours, then some data. */
function jpeg({ width, height, components = 3, orientation, little = false, body = 40 }) {
  const u16 = (n) => (little ? [n & 255, n >> 8] : [n >> 8, n & 255]);
  const u32 = (n) => (little ? [...u16(n), 0, 0] : [0, 0, ...u16(n)]);
  const exif = orientation
    ? [0x45, 0x78, 0x69, 0x66, 0, 0, ...(little ? [0x49, 0x49] : [0x4d, 0x4d]), ...u16(42), ...u32(8), ...u16(1), ...u16(0x0112), ...u16(3), ...u32(1), ...u16(orientation), 0, 0, ...u32(0)]
    : [];
  const app1 = exif.length ? [0xff, 0xe1, 0, exif.length + 2, ...exif] : [];
  const sof = [0xff, 0xc0, 0, 8 + components * 3, 8, height >> 8, height & 255, width >> 8, width & 255, components, ...Array(components * 3).fill(1)];
  return Uint8Array.from([0xff, 0xd8, ...app1, 0xff, 0xc4, 0, 4, 9, 9, ...sof, ...Array(body).fill(0xab), 0xff, 0xd9]);
}

test('the header tells size, colours and which way is up', () => {
  assert.deepEqual(readJpeg(jpeg({ width: 1240, height: 1754 })), { width: 1240, height: 1754, components: 3, rotate: 0 });
  assert.deepEqual(readJpeg(jpeg({ width: 10, height: 20, components: 1, orientation: 6 })), { width: 10, height: 20, components: 1, rotate: 90 });
  assert.equal(readJpeg(jpeg({ width: 10, height: 20, orientation: 3, little: true })).rotate, 180);
  assert.equal(readJpeg(jpeg({ width: 10, height: 20, orientation: 8 })).rotate, 270);
  assert.throws(() => readJpeg(Uint8Array.from([0x89, 0x50, 0x4e, 0x47])));
  assert.throws(() => readJpeg(jpeg({ width: 10, height: 20 }).subarray(0, 12)));
});

test('every page is its picture as it was, and the table of the PDF finds each object', () => {
  const pages = [jpeg({ width: 1240, height: 1754 }), jpeg({ width: 2000, height: 1000, components: 1, orientation: 6, body: 300 })];
  const parts = [];
  writeScanPdf(pages.length, (i) => pages[i], (b) => parts.push(Buffer.from(b)));
  const pdf = Buffer.concat(parts);
  const text = pdf.toString('latin1');

  assert.ok(text.startsWith('%PDF-1.4'));
  assert.ok(text.endsWith('%%EOF\n'));
  assert.match(text, /\/Count 2 \/Kids \[3 0 R 6 0 R\]/);
  assert.match(text, /\/MediaBox \[0 0 595\.\d\d 842\.00\] \/Rotate 0/);
  assert.match(text, /\/MediaBox \[0 0 842\.00 421\.00\] \/Rotate 90/);
  for (const page of pages) assert.ok(pdf.includes(Buffer.from(page)));

  const start = Number(/startxref\n(\d+)/.exec(text)[1]);
  assert.ok(text.slice(start).startsWith('xref\n0 9\n'));
  const rows = text.slice(start).split('\n').slice(3, 11);
  rows.forEach((row, i) => assert.ok(text.slice(Number(row.slice(0, 10))).startsWith(`${i + 1} 0 obj\n`), row));
  assert.equal(rows.every((r) => r.length === 19), true, 'each line of the table is 20 bytes with its end');
});

test('a scan is named after the moment', () => {
  assert.equal(scanName('Scan', new Date(2026, 0, 5, 7, 8)), 'Scan 2026-01-05 07.08');
});
