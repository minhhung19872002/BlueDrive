import { Directory, File, Paths } from 'expo-file-system';
import { clearSharedPayloads, getResolvedSharedPayloadsAsync, getSharedPayloads } from 'expo-sharing';
import { Platform } from 'react-native';

import type { UploadSource } from './upload';

const supported = Platform.OS === 'android' || Platform.OS === 'ios';

/** Something another app shared waits to be saved. */
export function hasIncoming(): boolean {
  try {
    return supported && getSharedPayloads().length > 0;
  } catch {
    return false;
  }
}

/** The shared files; shared text and links become one text file. */
export async function readIncoming(textName: string): Promise<UploadSource[]> {
  const raw = getSharedPayloads();
  const text = raw.filter((p) => p.shareType === 'text' || p.shareType === 'url').map((p) => p.value).filter(Boolean);
  const files: UploadSource[] = [];
  if (raw.some((p) => p.shareType !== 'text' && p.shareType !== 'url')) {
    for (const p of await getResolvedSharedPayloadsAsync())
      if (p.contentUri && p.shareType !== 'text' && p.shareType !== 'url')
        files.push({ uri: p.contentUri, name: p.originalName, mimeType: p.contentMimeType ?? p.mimeType, size: p.contentSize });
  }
  if (text.length > 0) {
    const dir = new Directory(Paths.cache, 'incoming');
    dir.create({ intermediates: true, idempotent: true });
    const note = new File(dir, textName);
    note.create({ overwrite: true });
    note.writeSync(text.join('\n'));
    files.push({ uri: note.uri, name: textName, mimeType: 'text/plain', size: note.size });
  }
  return files;
}

export function clearIncoming() {
  if (supported) clearSharedPayloads();
}
