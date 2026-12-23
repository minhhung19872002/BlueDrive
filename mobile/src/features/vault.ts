import { Directory, Paths } from 'expo-file-system';
import { Image } from 'expo-image';
import * as SecureStore from 'expo-secure-store';
import { useEffect } from 'react';
import { AppState } from 'react-native';

import { ApiError } from '@/api/client';
import { vaultApi } from '@/api/endpoints';
import type { Vault } from '@/api/types';
import { t } from '@/i18n';
import { useAuth } from '@/store/auth';
import { queryClient } from '@/store/query';
import { useTransfers } from '@/store/transfers';
import { useVault } from '@/store/vault';
import { BlueIdSignInError, signInWithBlueId } from './blueid';
import { closesAfter, samePerson } from './vaultPlan';

/** Set while pictures and copies of vault files may be on the phone, also when the app was closed with the vault open. */
const TRACES = 'bd.vaultTraces';
const TELL_EVERY = 60_000;

/** Takes everything of the vault off this phone: lists and pictures in memory, cached pictures, copies made for sharing. */
async function clearTraces() {
  if ((await SecureStore.getItemAsync(TRACES)) !== '1') return;
  void queryClient.resetQueries();
  await Promise.allSettled([Image.clearMemoryCache(), Image.clearDiskCache()]);
  const copies = new Directory(Paths.cache, 'downloads');
  if (copies.exists) copies.delete();
  await SecureStore.deleteItemAsync(TRACES);
}

async function apply(v: Vault) {
  if (v.open) await SecureStore.setItemAsync(TRACES, '1');
  const opens = v.open && !useVault.getState().vault?.open;
  useVault.getState().setVault(v);
  if (!v.open) await clearTraces();
  // Screens that were waiting for it.
  else if (opens) void queryClient.invalidateQueries();
}

/** What the server says about the vault. Without an answer the vault counts as closed here. */
export async function refreshVault() {
  if (!useAuth.getState().user?.personalWorkspaceId) return;
  try {
    await apply(await vaultApi.get());
  } catch {
    const v = useVault.getState().vault;
    if (v?.open) await apply({ ...v, open: false, expiresAt: null });
  }
}

/** Closes the vault; `here`: on this phone only (it was left alone), otherwise everywhere. */
export async function lockVault(here = false) {
  const { vault: v, setVault } = useVault.getState();
  // Off the screen first, whatever the network does; what is loaded goes after the server has closed it, or it would come right back.
  const closed = { workspaceId: v?.workspaceId ?? null, open: false, expiresAt: null };
  setVault(closed);
  try {
    await apply(await vaultApi.lock(here));
  } catch (e) {
    await apply(closed);
    throw e;
  }
}

/** Opens the vault: a new sign-in at BlueID with two steps, unless the last one still counts. */
export async function unlockVault() {
  const needsSignIn = (e: unknown) => e instanceof ApiError && e.problem?.code === 'vault_sign_in';
  try {
    await apply(await vaultApi.open());
    return;
  } catch (e) {
    if (!needsSignIn(e)) throw e;
  }
  const { blueId, accessToken, setTokens } = useAuth.getState();
  if (!blueId) throw new BlueIdSignInError(t('common.sessionExpired'));
  const tokens = await signInWithBlueId(blueId, null, true);
  if (!samePerson(accessToken, tokens.accessToken)) throw new BlueIdSignInError(t('vault.otherPerson'));
  await setTokens(tokens);
  try {
    await apply(await vaultApi.open());
  } catch (e) {
    if (needsSignIn(e)) throw new BlueIdSignInError(t('vault.notConfirmed'));
    throw e;
  }
}

/** Signing out: nothing of the vault stays on the phone. */
export async function forgetVault() {
  useVault.getState().setVault(null);
  await clearTraces().catch(() => undefined);
}

/** Keeps the vault open while the person works in the app, and closes it when the phone was put away. */
export function useVaultWatch(signedIn: boolean) {
  const open = useVault((s) => s.vault?.open ?? false);
  const expiresAt = useVault((s) => s.vault?.expiresAt ?? null);

  useEffect(() => {
    if (signedIn) void refreshVault();
  }, [signedIn]);

  useEffect(() => {
    if (!open) return;
    let awaySince: number | null = null;
    const sub = AppState.addEventListener('change', (state) => {
      if (state === 'background') awaySince = Date.now();
      else if (state === 'active' && awaySince) {
        const away = Date.now() - awaySince;
        awaySince = null;
        if (closesAfter(away)) lockVault(true).catch(() => undefined);
        else void refreshVault();
      }
    });
    const timer = setInterval(() => {
      const s = useVault.getState();
      if (!s.touched && useTransfers.getState().items.length === 0) return;
      s.untouch();
      vaultApi.extend().then(apply).catch(() => undefined);
    }, TELL_EVERY);
    return () => {
      sub.remove();
      clearInterval(timer);
    };
  }, [open]);

  useEffect(() => {
    if (!open || !expiresAt) return;
    const timer = setTimeout(() => void refreshVault(), Math.max(0, new Date(expiresAt).getTime() - Date.now()) + 500);
    return () => clearTimeout(timer);
  }, [open, expiresAt]);
}
