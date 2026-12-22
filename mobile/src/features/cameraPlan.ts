/** What automatic camera upload takes and how it names it (OD-196). No imports: tests/cameraPlan.test.mjs runs it without the app. */
export interface CameraAsset {
  id: string;
  filename: string | null;
  mediaType: string;
  /** Epoch milliseconds; null when the phone does not know: Android leaves it out of pictures copied from another phone, among others. */
  creationTime: number | null;
  modificationTime: number | null;
}

/** When it was taken, or else last changed. */
const takenAt = (a: CameraAsset) => a.creationTime ?? a.modificationTime;

const pad = (n: number, width = 2) => String(n).padStart(width, '0');

/** Photos and videos taken since the upload was switched on and not uploaded yet, oldest first. */
export function pendingAssets(assets: CameraAsset[], since: number, done: ReadonlySet<string>): CameraAsset[] {
  return assets
    .filter((a) => (a.mediaType === 'image' || a.mediaType === 'video') && (takenAt(a) ?? -1) >= since && !done.has(a.id))
    .sort((a, b) => takenAt(a)! - takenAt(b)!);
}

/** A page of the library, last changed first, reaches further back than the start: no older page is needed. */
export const reachesStart = (page: CameraAsset[], since: number) => page.some((a) => a.modificationTime !== null && a.modificationTime < since);

/**
 * "2026/12/20261222_101530_IMG_0001.HEIC": a folder a month, and the capture time in the name — phones reuse IMG_0001, so a name that is
 * already there means the same picture (uploaded before the app was installed again), not another one.
 */
export function cameraPath(a: CameraAsset): string {
  const d = new Date(takenAt(a) ?? 0);
  const day = `${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}`;
  const time = `${pad(d.getHours())}${pad(d.getMinutes())}${pad(d.getSeconds())}`;
  const name = (a.filename ?? (a.mediaType === 'video' ? 'video.mp4' : 'photo.jpg')).replace(/[\\/:*?"<>|\u0000-\u001f]/g, '_').trim();
  return `${d.getFullYear()}/${pad(d.getMonth() + 1)}/${day}_${time}_${name}`;
}

export type UploadOutcome = 'done' | 'skip' | 'stop';

/** After an answer of the server: go on with the next one, leave this one for good, or stop and try again later. */
export function uploadOutcome(status: number, code?: string): UploadOutcome {
  if (status >= 200 && status < 300) return 'done';
  // Already there (see cameraPath).
  if (status === 409) return 'done';
  // Never accepted, whatever the drive has left. Everything else (full drive, no network, signed out) concerns every file.
  if (code === 'file_too_large' || code === 'file_type_blocked') return 'skip';
  return 'stop';
}
