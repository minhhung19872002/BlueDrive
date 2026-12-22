import * as BackgroundTask from 'expo-background-task';
import { File } from 'expo-file-system';
import * as MediaLibrary from 'expo-media-library';
import * as Network from 'expo-network';
import * as TaskManager from 'expo-task-manager';
import { useEffect } from 'react';
import { AppState, Platform } from 'react-native';

import { ApiError, errorMessage } from '@/api/client';
import { driveApi } from '@/api/endpoints';
import { t } from '@/i18n';
import { useAuth } from '@/store/auth';
import { useCameraUpload } from '@/store/cameraUpload';
import { invalidateData } from '@/store/query';
import { newTransferId, useTransfers } from '@/store/transfers';
import { cameraPath, pendingAssets, reachesStart, uploadOutcome, type CameraAsset } from './cameraPlan';
import { isUploading, MAX_UPLOAD_BYTES, uploadOne } from './upload';

const TASK = 'bluedrive-camera-upload';
const PAGE = 200;
/** Most files a round looks up and sends; the next round goes on. */
const ROUND = 100;

async function onWifi(): Promise<boolean> {
  const { type } = await Network.getNetworkStateAsync();
  return type === Network.NetworkStateType.WIFI || type === Network.NetworkStateType.ETHERNET;
}

const photoPermission = Platform.OS === 'android' ? (['photo', 'video'] as MediaLibrary.GranularPermission[]) : undefined;

async function findPending(since: number, done: ReadonlySet<string>): Promise<CameraAsset[]> {
  const found: CameraAsset[] = [];
  for (let offset = 0; ; offset += PAGE) {
    const page: CameraAsset[] = await new MediaLibrary.Query()
      // By the last change: every picture has one, and it is never before the picture was taken.
      .orderBy({ key: MediaLibrary.AssetField.MODIFICATION_TIME, ascending: false })
      .limit(PAGE)
      .offset(offset)
      .exeForMetadata();
    found.push(...page);
    if (page.length < PAGE || reachesStart(page, since)) break;
  }
  return pendingAssets(found, since, done);
}

async function round(background: boolean) {
  const settings = useCameraUpload.getState();
  if (!settings.enabled || useAuth.getState().status !== 'signedIn' || isUploading()) return;
  if (settings.wifiOnly && !(await onWifi())) return;
  if (!(await MediaLibrary.getPermissionsAsync(false, photoPermission)).granted) {
    settings.setProblem(t('cameraUpload.noPermission'));
    return;
  }
  const done = new Set(settings.done);
  const pending = (await findPending(settings.since, done)).slice(0, ROUND);
  if (pending.length === 0) {
    settings.setProblem(null);
    return;
  }
  const folder = await driveApi.specialFolder('camera-roll');
  const transferId = newTransferId();
  if (!background) useTransfers.getState().start({ id: transferId, kind: 'upload', name: '', progress: 0, label: '' });
  let sent = 0;
  const settle = (id: string, uploaded: number) => {
    done.add(id);
    useCameraUpload.getState().change({ done: [...done], uploaded: useCameraUpload.getState().uploaded + uploaded });
  };
  try {
    for (let i = 0; i < pending.length; i++) {
      // Switched off, signed out, or off Wi-Fi in the middle of a round.
      const now = useCameraUpload.getState();
      if (!now.enabled || useAuth.getState().status !== 'signedIn' || (now.wifiOnly && !(await onWifi()))) return;
      const asset = pending[i];
      const uri = await new MediaLibrary.Asset(asset.id).getUri();
      // Android's library also holds pictures other apps saved: only what the camera took.
      if (Platform.OS === 'android' && !decodeURIComponent(uri).includes('/DCIM/')) {
        settle(asset.id, 0);
        continue;
      }
      const path = cameraPath(asset);
      const file = new File(uri);
      const size = file.size;
      if (size > MAX_UPLOAD_BYTES) {
        settle(asset.id, 0);
        continue;
      }
      try {
        const source = { uri, name: path.split('/').pop()!, mimeType: file.type || null, size };
        await uploadOne(source, folder.workspaceId, folder.id, transferId, i, pending.length, { relativePath: path, conflict: 'fail' });
        settle(asset.id, 1);
        sent++;
      } catch (e) {
        if ((e as Error)?.name === 'AbortError') return;
        const outcome = e instanceof ApiError ? uploadOutcome(e.status, e.problem?.code) : 'stop';
        if (outcome === 'stop') throw e;
        settle(asset.id, 0);
      }
    }
    useCameraUpload.getState().setProblem(null);
  } finally {
    useTransfers.getState().finish(transferId);
    if (sent > 0) await invalidateData();
  }
}

let running: Promise<void> | null = null;

/** One round of automatic camera upload; does nothing when it is off or not on Wi-Fi. */
export function runCameraUpload(background = false): Promise<void> {
  running ??= round(background)
    .catch((e) => useCameraUpload.getState().setProblem(errorMessage(e)))
    .finally(() => {
      running = null;
    });
  return running;
}

/** Switches it on: asks for the photos, remembers from when, and registers the background round. False: the photos were refused. */
export async function enableCameraUpload(withExisting: boolean): Promise<boolean> {
  const permission = await MediaLibrary.requestPermissionsAsync(false, photoPermission);
  if (!permission.granted) return false;
  useCameraUpload.getState().change({ enabled: true, since: withExisting ? 0 : Date.now() });
  if (await TaskManager.isAvailableAsync()) await BackgroundTask.registerTaskAsync(TASK, { minimumInterval: 15 });
  void runCameraUpload();
  return true;
}

export async function disableCameraUpload() {
  useCameraUpload.getState().change({ enabled: false });
  await stopBackground();
}

export async function stopBackground() {
  if ((await TaskManager.isAvailableAsync()) && (await TaskManager.isTaskRegisteredAsync(TASK))) await BackgroundTask.unregisterTaskAsync(TASK);
}

/** Rounds after signing in and whenever the app comes back to the front. */
export function useCameraRounds(signedIn: boolean) {
  useEffect(() => {
    if (!signedIn) return;
    void runCameraUpload();
    const sub = AppState.addEventListener('change', (state) => {
      if (state === 'active') void runCameraUpload();
    });
    return () => sub.remove();
  }, [signedIn]);
}

// The system starts the app without screens for this: the session is read from the device first. Imported by index.ts, not only by a screen.
TaskManager.defineTask(TASK, async () => {
  try {
    if (useAuth.getState().status !== 'signedIn') {
      const { hasSession } = await useAuth.getState().hydrate();
      if (!hasSession) return BackgroundTask.BackgroundTaskResult.Success;
      useCameraUpload.getState().load();
      useAuth.getState().markSignedIn();
    }
    await runCameraUpload(true);
    return BackgroundTask.BackgroundTaskResult.Success;
  } catch {
    // For instance the keychain of a locked phone: the next round tries again.
    return BackgroundTask.BackgroundTaskResult.Failed;
  }
});
