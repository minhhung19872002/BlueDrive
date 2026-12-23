import { ApiError, refreshTokens } from '@/api/client';
import { authApi } from '@/api/endpoints';
import type { UserProfile } from '@/api/types';
import type { BlueIdTokens } from '@/features/blueid';
import { forgetPush } from '@/features/push';
import { forgetVault } from '@/features/vault';
import { useCameraUpload } from '@/store/cameraUpload';
import { useOffline } from '@/store/offline';
import { queryClient } from '@/store/query';
import { useAuth } from '@/store/auth';

/** The person of the session, and of the copies kept on this device. */
function signedInAs(me: UserProfile) {
  useAuth.getState().setUser(me);
  useOffline.getState().claim(useAuth.getState().serverUrl, me);
  useCameraUpload.getState().claim(useAuth.getState().serverUrl, me.id);
}

/** Restore the session saved in SecureStore: verify it with /auth/me (refreshing tokens if needed). */
export async function bootstrapSession(): Promise<{ error?: string; offline?: boolean }> {
  const auth = useAuth.getState();
  const { hasSession } = await auth.hydrate();
  useOffline.getState().load();
  useCameraUpload.getState().load();
  if (!hasSession) {
    await useAuth.getState().clearSession();
    return {};
  }
  try {
    const me = await authApi.me();
    signedInAs(me);
    useAuth.getState().markSignedIn();
    return {};
  } catch (e) {
    if (e instanceof ApiError && (e.status === 401 || (e.status === 403 && !e.problem?.code))) {
      if (useAuth.getState().refreshToken) {
        // 403 on /me is unexpected; try one rotation before giving up.
        try {
          await refreshTokens();
          const me = await authApi.me();
          signedInAs(me);
          useAuth.getState().markSignedIn();
          return {};
        } catch {
          // fall through
        }
      }
      await useAuth.getState().clearSession();
      return {};
    }
    // No connection: the files kept on this device still open (OD-198); every other screen offers to try again.
    const { owner, files } = useOffline.getState();
    if (e instanceof ApiError && e.status === 0 && files.length > 0 && owner?.server === useAuth.getState().serverUrl) {
      useAuth.getState().setUser(owner.user);
      useAuth.getState().markSignedIn();
      return { offline: true };
    }
    return { error: e instanceof Error ? e.message : String(e) };
  }
}

/** BlueID sign-in (step B5): keep the tokens, load the person from /auth/me, the re-challenge has been answered. */
export async function completeBlueIdSignIn(tokens: BlueIdTokens) {
  queryClient.clear();
  await useAuth.getState().setTokens(tokens);
  const me = await authApi.me();
  signedInAs(me);
  await useAuth.getState().setPendingClaims(null);
  useAuth.getState().markSignedIn();
}

/** Wipe tokens and cached data on this device. */
export async function signOut() {
  await forgetPush();
  await useAuth.getState().clearSession();
  useOffline.getState().clear();
  useCameraUpload.getState().clear();
  await forgetVault();
  queryClient.clear();
}
