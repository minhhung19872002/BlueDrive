import { ApiError, refreshTokens } from '@/api/client';
import { authApi } from '@/api/endpoints';
import type { BlueIdTokens } from '@/features/blueid';
import { queryClient } from '@/store/query';
import { useAuth } from '@/store/auth';

/** Restore the session saved in SecureStore: verify it with /auth/me (refreshing tokens if needed). */
export async function bootstrapSession(): Promise<{ error?: string }> {
  const auth = useAuth.getState();
  const { hasSession } = await auth.hydrate();
  if (!hasSession) {
    await useAuth.getState().clearSession();
    return {};
  }
  try {
    const me = await authApi.me();
    useAuth.getState().setUser(me);
    useAuth.getState().markSignedIn();
    return {};
  } catch (e) {
    if (e instanceof ApiError && (e.status === 401 || e.status === 403)) {
      if (useAuth.getState().refreshToken) {
        // 403 on /me is unexpected; try one rotation before giving up.
        try {
          await refreshTokens();
          const me = await authApi.me();
          useAuth.getState().setUser(me);
          useAuth.getState().markSignedIn();
          return {};
        } catch {
          // fall through
        }
      }
      await useAuth.getState().clearSession();
      return {};
    }
    return { error: e instanceof Error ? e.message : String(e) };
  }
}

/** BlueID sign-in (step B5): keep the tokens, load the person from /auth/me, the re-challenge has been answered. */
export async function completeBlueIdSignIn(tokens: BlueIdTokens) {
  queryClient.clear();
  await useAuth.getState().setTokens(tokens);
  const me = await authApi.me();
  useAuth.getState().setUser(me);
  await useAuth.getState().setPendingClaims(null);
  useAuth.getState().markSignedIn();
}

/** Wipe tokens and cached data on this device. */
export async function signOut() {
  await useAuth.getState().clearSession();
  queryClient.clear();
}
