import * as SecureStore from 'expo-secure-store';
import { create } from 'zustand';

import type { UserProfile } from '@/api/types';
import type { BlueIdMobileConfig, BlueIdTokens } from '@/features/blueid';

const K = {
  server: 'bd.server',
  blueId: 'bd.blueId',
  claims: 'bd.claims',
  access: 'bd.access',
  accessExp: 'bd.accessExp',
  refresh: 'bd.refresh',
  biometric: 'bd.biometric',
} as const;

export type AuthStatus = 'loading' | 'signedOut' | 'signedIn';

interface AuthState {
  status: AuthStatus;
  serverUrl: string;
  accessToken: string | null;
  accessExpiresAt: number;
  refreshToken: string | null;
  user: UserProfile | null;
  biometricEnabled: boolean;
  locked: boolean;
  /** BlueID's public-client configuration of the server (step B5); null until the server has been asked. */
  blueId: BlueIdMobileConfig | null;
  /** BlueID re-challenge (insufficient_claims) to send with the next sign-in. */
  pendingClaims: string | null;
  setBlueId: (cfg: BlueIdMobileConfig | null) => Promise<void>;
  setTokens: (tokens: BlueIdTokens) => Promise<void>;
  setPendingClaims: (claims: string | null) => Promise<void>;
  /** Load persisted values from SecureStore (tokens are verified later by bootstrap). */
  hydrate: () => Promise<{ hasSession: boolean }>;
  setServerUrl: (url: string) => Promise<void>;
  setUser: (u: UserProfile) => void;
  markSignedIn: () => void;
  clearSession: () => Promise<void>;
  setBiometricEnabled: (v: boolean) => Promise<void>;
  setLocked: (v: boolean) => void;
}

/** Normalize "drive.example.gov.vn/" → "https://drive.example.gov.vn". */
export function normalizeServerUrl(input: string): string {
  let s = input.trim();
  if (!s) return '';
  if (!/^https?:\/\//i.test(s)) s = `https://${s}`;
  return s.replace(/\/+$/, '').replace(/\/api\/v1$/i, '');
}

export const useAuth = create<AuthState>((set, get) => ({
  status: 'loading',
  serverUrl: '',
  accessToken: null,
  accessExpiresAt: 0,
  refreshToken: null,
  user: null,
  biometricEnabled: false,
  locked: false,
  blueId: null,
  pendingClaims: null,

  setBlueId: async (cfg) => {
    if (cfg) await SecureStore.setItemAsync(K.blueId, JSON.stringify(cfg));
    else await SecureStore.deleteItemAsync(K.blueId);
    set({ blueId: cfg });
  },

  setTokens: async (tk) => {
    await Promise.all([
      SecureStore.setItemAsync(K.access, tk.accessToken),
      SecureStore.setItemAsync(K.accessExp, String(tk.accessExpiresAt)),
      SecureStore.setItemAsync(K.refresh, tk.refreshToken),
    ]);
    set({ accessToken: tk.accessToken, accessExpiresAt: tk.accessExpiresAt, refreshToken: tk.refreshToken });
  },

  setPendingClaims: async (claims) => {
    if (claims) await SecureStore.setItemAsync(K.claims, claims);
    else await SecureStore.deleteItemAsync(K.claims);
    set({ pendingClaims: claims });
  },

  hydrate: async () => {
    const [blueIdJson, claims] = await Promise.all([SecureStore.getItemAsync(K.blueId), SecureStore.getItemAsync(K.claims)]);
    let blueId: BlueIdMobileConfig | null = null;
    try {
      blueId = blueIdJson ? (JSON.parse(blueIdJson) as BlueIdMobileConfig) : null;
    } catch {
      blueId = null;
    }
    set({ blueId, pendingClaims: claims });
    const [server, access, exp, refresh, bio] = await Promise.all([
      SecureStore.getItemAsync(K.server),
      SecureStore.getItemAsync(K.access),
      SecureStore.getItemAsync(K.accessExp),
      SecureStore.getItemAsync(K.refresh),
      SecureStore.getItemAsync(K.biometric),
    ]);
    const biometricEnabled = bio === '1';
    set({
      serverUrl: server ?? '',
      accessToken: access,
      accessExpiresAt: exp ? Number(exp) : 0,
      refreshToken: refresh,
      biometricEnabled,
      // Lock on cold start when a session exists and biometric unlock is on.
      locked: biometricEnabled && !!refresh,
    });
    return { hasSession: !!refresh && !!server };
  },

  setServerUrl: async (url) => {
    const v = normalizeServerUrl(url);
    await SecureStore.setItemAsync(K.server, v);
    set({ serverUrl: v });
  },

  setUser: (u) => set({ user: u }),
  markSignedIn: () => set({ status: 'signedIn' }),

  clearSession: async () => {
    await Promise.all([
      SecureStore.deleteItemAsync(K.access),
      SecureStore.deleteItemAsync(K.accessExp),
      SecureStore.deleteItemAsync(K.refresh),
    ]);
    set({ accessToken: null, accessExpiresAt: 0, refreshToken: null, user: null, status: 'signedOut', locked: false });
  },

  setBiometricEnabled: async (v) => {
    await SecureStore.setItemAsync(K.biometric, v ? '1' : '0');
    set({ biometricEnabled: v });
  },

  setLocked: (v) => set({ locked: v && get().biometricEnabled }),
}));
