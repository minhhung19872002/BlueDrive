import { Directory, File, Paths } from 'expo-file-system';
import { create } from 'zustand';

import type { MediaType, UserProfile } from '@/api/types';

/** A file kept on the device (OD-198). Its content is offline/<id>/<versionId>/<name>. */
export interface OfflineFile {
  id: string;
  versionId: string;
  name: string;
  mimeType: string;
  extension: string;
  mediaType: MediaType;
  sizeBytes: number;
  savedAt: string;
}

/** Whose copies these are: another person or server on this device never sees them. */
interface Owner {
  server: string;
  user: UserProfile;
}

interface OfflineState {
  owner: Owner | null;
  files: OfflineFile[];
  load: () => void;
  /** Binds the copies to the signed-in person; copies of someone else are erased. */
  claim: (server: string, user: UserProfile) => void;
  put: (file: OfflineFile) => void;
  drop: (id: string) => void;
  clear: () => void;
}

const root = () => new Directory(Paths.document, 'offline');
const index = () => new File(root(), 'index.json');

export const offlineDir = (id: string, versionId: string) => new Directory(root(), id, versionId);
export const offlineFile = (f: OfflineFile) => new File(offlineDir(f.id, f.versionId), f.name);

export function erase(dir: Directory) {
  try {
    if (dir.exists) dir.delete();
  } catch {
    // Still open in another app: it goes with the next clean-up.
  }
}

export const useOffline = create<OfflineState>((set, get) => {
  const save = (owner: Owner | null, files: OfflineFile[]) => {
    set({ owner, files });
    root().create({ intermediates: true, idempotent: true });
    index().writeSync(JSON.stringify({ owner, files }));
  };
  return {
    owner: null,
    files: [],
    load: () => {
      try {
        const file = index();
        if (!file.exists) return;
        const saved = JSON.parse(file.textSync()) as { owner: Owner | null; files: OfflineFile[] };
        set({ owner: saved.owner, files: saved.files.filter((f) => offlineFile(f).exists) });
      } catch {
        // An unreadable index: start again without copies.
        get().clear();
      }
    },
    claim: (server, user) => {
      const { owner, files } = get();
      if (owner && (owner.server !== server || owner.user.id !== user.id)) get().clear();
      else if (files.length > 0) save({ server, user }, files);
      set({ owner: { server, user } });
    },
    put: (file) => {
      const old = get().files.find((f) => f.id === file.id);
      save(get().owner, [file, ...get().files.filter((f) => f.id !== file.id)]);
      if (old && old.versionId !== file.versionId) erase(offlineDir(old.id, old.versionId));
    },
    drop: (id) => {
      save(get().owner, get().files.filter((f) => f.id !== id));
      erase(new Directory(root(), id));
    },
    clear: () => {
      set({ owner: null, files: [] });
      erase(root());
    },
  };
});
