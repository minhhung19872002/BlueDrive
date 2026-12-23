import * as IntentLauncher from 'expo-intent-launcher';
import * as Sharing from 'expo-sharing';
import { router } from 'expo-router';
import { useEffect } from 'react';
import { AppState, Platform } from 'react-native';

import { ApiError, errorMessage } from '@/api/client';
import { driveApi } from '@/api/endpoints';
import type { FileDetail } from '@/api/types';
import { t } from '@/i18n';
import { useAuth } from '@/store/auth';
import { erase, offlineDir, offlineFile, useOffline, type OfflineFile } from '@/store/offline';
import { toast } from '@/store/toast';
import { previewKind } from '@/utils/format';
import { confirmUnscanned, downloadTo } from './download';
import { offlineStep, type OfflineAnswer } from './offlinePlan';

/** Coming back to the app checks the copies at most this often. */
const CHECK_EVERY_MS = 5 * 60_000;
/** Android: Intent.FLAG_GRANT_READ_URI_PERMISSION, so the chosen app may read the one file. */
const GRANT_READ = 1;

/** Files in the Personal Vault are never kept on the phone (OD-013). */
const mayKeep = (f: FileDetail) => f.access.canDownload && f.workspaceType !== 'vault';

const currentVersion = (f: FileDetail) => f.versions.find((v) => v.isCurrent)?.id;

async function save(f: FileDetail) {
  const versionId = currentVersion(f);
  if (!versionId) throw new Error(t('common.error'));
  const dir = offlineDir(f.id, versionId);
  // What an interrupted download left.
  if (!useOffline.getState().files.some((k) => k.id === f.id && k.versionId === versionId)) erase(dir);
  const { file, mimeType, name } = await downloadTo(dir, f.id);
  // Signed out meanwhile: nothing stays behind.
  if (useAuth.getState().status !== 'signedIn') {
    file.delete();
    return;
  }
  useOffline.getState().put({
    id: f.id, versionId, name, mimeType, extension: f.extension, mediaType: f.mediaType, sizeBytes: f.sizeBytes, savedAt: new Date().toISOString(),
  });
}

/** "Giữ offline": the current version is copied to the app's own storage and follows the file from then on. */
export async function keepOffline(id: string) {
  try {
    const f = await driveApi.file(id);
    if (!mayKeep(f) || f.contentBlocked) {
      toast.error(t('offline.notAllowed'));
      return;
    }
    confirmUnscanned(f, () => void saveAndTell(f));
  } catch (e) {
    toast.error(t('download.failed', { error: errorMessage(e) }));
  }
}

async function saveAndTell(f: FileDetail) {
  try {
    await save(f);
    toast.success(t('offline.kept', { name: f.name }));
  } catch (e) {
    if ((e as Error)?.name === 'AbortError') return;
    toast.error(t('download.failed', { error: errorMessage(e) }));
  }
}

export function removeOffline(id: string) {
  useOffline.getState().drop(id);
  toast.success(t('offline.removed'));
}

let running: Promise<void> | null = null;
let checkedAt = 0;

async function check() {
  for (const kept of useOffline.getState().files) {
    if (useAuth.getState().status !== 'signedIn') return;
    let file: FileDetail | null = null;
    let answer: OfflineAnswer;
    try {
      file = await driveApi.file(kept.id);
      answer = { kind: 'file', versionId: currentVersion(file), canDownload: mayKeep(file), blocked: file.contentBlocked, deleted: file.isDeleted };
    } catch (e) {
      answer = { kind: 'error', status: e instanceof ApiError ? e.status : 0, code: e instanceof ApiError ? e.problem?.code : undefined };
      // No connection: the others would fail the same way.
      if (answer.status === 0) return;
    }
    // Taken off the list while the server was asked.
    if (!useOffline.getState().files.some((f) => f.id === kept.id)) continue;
    const step = offlineStep(kept.versionId, answer);
    if (step === 'remove') useOffline.getState().drop(kept.id);
    else if (step === 'refresh' && file) {
      try {
        await save(file);
      } catch {
        // The older copy stays; the next check tries again.
      }
    }
  }
}

/** Compares every copy with the server: new versions are fetched, files no longer reachable are erased. */
export function checkOffline(): Promise<void> {
  checkedAt = Date.now();
  running ??= check().finally(() => {
    running = null;
  });
  return running;
}

/** Checks after signing in and when the app comes back to the front. */
export function useOfflineChecks(signedIn: boolean) {
  useEffect(() => {
    if (!signedIn) return;
    void checkOffline();
    const sub = AppState.addEventListener('change', (state) => {
      if (state === 'active' && Date.now() - checkedAt > CHECK_EVERY_MS) void checkOffline();
    });
    return () => sub.remove();
  }, [signedIn]);
}

/** Pictures, video, sound and text open in the app; documents in the app the device has for them (ONLYOFFICE needs the server). */
export async function openOffline(f: OfflineFile) {
  const kind = previewKind(f);
  if (kind === 'image' || kind === 'video' || kind === 'audio' || kind === 'text') {
    router.push({ pathname: '/offline/[id]', params: { id: f.id } });
    return;
  }
  const file = offlineFile(f);
  try {
    if (Platform.OS === 'android')
      await IntentLauncher.startActivityAsync('android.intent.action.VIEW', { data: file.contentUri, type: f.mimeType, flags: GRANT_READ });
    else await Sharing.shareAsync(file.uri, { mimeType: f.mimeType, dialogTitle: f.name });
  } catch {
    toast.error(t('offline.noApp'));
  }
}
