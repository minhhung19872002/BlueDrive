import { Directory, File, FileMode, Paths } from 'expo-file-system';

import { t } from '@/i18n';
import { newTransferId } from '@/store/transfers';
import { writeScanPdf } from './scanPdf';
import { uploadFiles } from './upload';

/** Pages of one scan. */
const MAX_PAGES = 50;

/** Opens the system's document scanner (edges, straightening, several pages). Returns the pages as pictures, none when the person gave up. */
export async function scanPages(): Promise<string[]> {
  // Loaded here: the module throws while loading in an app built without it.
  const scanner = await import('react-native-document-scanner-plugin');
  try {
    const res = await scanner.default.scanDocument({ maxNumDocuments: MAX_PAGES, croppedImageQuality: 85 });
    return res.status === scanner.ScanDocumentResponseStatus.Success ? (res.scannedImages ?? []) : [];
  } catch {
    // No Google Play services, too little memory, or an iOS device without a camera.
    throw new Error(t('docScan.unsupported'));
  }
}

export function discardPages(pages: string[]) {
  for (const uri of pages) {
    try {
      new File(uri).delete();
    } catch {
      // the system clears its cache
    }
  }
}

/** Puts the pages in one PDF and uploads it. Returns false when it was not uploaded (the pages are kept, to try again). */
export async function uploadScan(pages: string[], name: string, workspaceId: string, folderId: string | null): Promise<boolean> {
  const dir = new Directory(Paths.cache, 'scans', newTransferId());
  dir.create({ intermediates: true, idempotent: true });
  try {
    const pdf = new File(dir, 'scan.pdf');
    pdf.create();
    const out = pdf.open(FileMode.WriteOnly);
    try {
      writeScanPdf(pages.length, (i) => new File(pages[i]).bytesSync(), (bytes) => out.writeBytesSync(bytes));
    } finally {
      out.close();
    }
    const failed = await uploadFiles([{ uri: pdf.uri, name: /\.pdf$/i.test(name) ? name : `${name}.pdf`, mimeType: 'application/pdf', size: pdf.size }], workspaceId, folderId);
    if (failed.length > 0) return false;
    discardPages(pages);
    return true;
  } finally {
    try {
      dir.delete();
    } catch {
      // best effort
    }
  }
}
