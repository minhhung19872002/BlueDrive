import { File, Paths } from 'expo-file-system';
import { create } from 'zustand';

/** Automatic camera upload (OD-196) of one person on one server; kept in the app's own storage. */
interface Saved {
  server: string;
  userId: string;
  enabled: boolean;
  wifiOnly: boolean;
  /** Photos taken before this (epoch ms) stay on the phone; 0 = the whole camera roll. */
  since: number;
  /** Library ids already uploaded, or never accepted. */
  done: string[];
  uploaded: number;
}

interface CameraUploadState extends Saved {
  /** Why the last round stopped; null while all is well. */
  problem: string | null;
  load: () => void;
  change: (patch: Partial<Saved>) => void;
  /** Settings of another person or server on this device are dropped. */
  claim: (server: string, userId: string) => void;
  setProblem: (problem: string | null) => void;
  clear: () => void;
}

const EMPTY: Saved = { server: '', userId: '', enabled: false, wifiOnly: true, since: 0, done: [], uploaded: 0 };
const store = () => new File(Paths.document, 'camera-upload.json');

export const useCameraUpload = create<CameraUploadState>((set, get) => ({
  ...EMPTY,
  problem: null,
  load: () => {
    try {
      const file = store();
      if (file.exists) set({ ...EMPTY, ...(JSON.parse(file.textSync()) as Saved) });
    } catch {
      set(EMPTY);
    }
  },
  change: (patch) => {
    set(patch);
    const { server, userId, enabled, wifiOnly, since, done, uploaded } = get();
    const file = store();
    file.create({ overwrite: true, intermediates: true });
    file.writeSync(JSON.stringify({ server, userId, enabled, wifiOnly, since, done, uploaded }));
  },
  claim: (server, userId) => {
    const s = get();
    if (s.server === server && s.userId === userId) return;
    get().change({ ...EMPTY, server, userId });
  },
  setProblem: (problem) => set({ problem }),
  clear: () => {
    set({ ...EMPTY, problem: null });
    const file = store();
    if (file.exists) file.delete();
  },
}));
