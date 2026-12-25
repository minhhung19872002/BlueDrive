import * as AuthSession from 'expo-auth-session';
import * as WebBrowser from 'expo-web-browser';

import { t } from '@/i18n';

// Closes the sign-in browser when BlueID sends the user back (expo-auth-session, SDK 58).
WebBrowser.maybeCompleteAuthSession();

/**
 * Where the app signs in when the server uses BlueID (docs/chuyen-sang-blueid.md, step B5): the server's GET /api/v1/auth/mobile.
 * The app is BlueID's public client (contract 1.19 section 3.1): code + PKCE S256, its own scheme, rotating refresh tokens.
 */
export interface BlueIdMobileConfig {
  issuer: string;
  clientId: string;
  resource: string;
  scopes: string;
  redirectUri: string;
}

export interface BlueIdTokens {
  accessToken: string;
  refreshToken: string;
  /** Epoch milliseconds. */
  accessExpiresAt: number;
}

/** Thrown when the user closed the sign-in page or BlueID refused: the login screen shows the message. */
export class BlueIdSignInError extends Error {}

/** The server's BlueID configuration, or null when the server still signs people in itself (404). */
export async function fetchBlueIdConfig(serverUrl: string): Promise<BlueIdMobileConfig | null> {
  // A mistyped address may never answer: the system waits over two minutes, with the address field locked meanwhile.
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), SERVER_TIMEOUT);
  try {
    const res = await fetch(`${serverUrl}/api/v1/auth/mobile`, { headers: { Accept: 'application/json' }, signal: controller.signal });
    if (res.status === 404) return null;
    if (!res.ok) throw new BlueIdSignInError(`${t('common.error')} (HTTP ${res.status})`);
    // Another site at that address answers with a page of its own.
    const cfg = (await res.json().catch(() => null)) as Partial<BlueIdMobileConfig> | null;
    return cfg?.issuer && cfg.clientId && cfg.redirectUri ? (cfg as BlueIdMobileConfig) : null;
  } catch (e) {
    throw e instanceof BlueIdSignInError ? e : new BlueIdSignInError(t('common.networkError'));
  } finally {
    clearTimeout(timer);
  }
}

const SERVER_TIMEOUT = 15_000;
const discoveries = new Map<string, Promise<AuthSession.DiscoveryDocument>>();

function discovery(issuer: string): Promise<AuthSession.DiscoveryDocument> {
  let d = discoveries.get(issuer);
  if (!d) {
    d = AuthSession.fetchDiscoveryAsync(issuer.replace(/\/+$/, ''));
    d.catch(() => discoveries.delete(issuer));
    discoveries.set(issuer, d);
  }
  return d;
}

function base64UrlDecode(s: string): string {
  const b64 = s.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (s.length % 4)) % 4);
  return atob(b64);
}

/** {"access_token":{"xms_cc":{"values":["cp1"]}, "nbf": …}} — always cp1; nbf only from a well-formed re-challenge (contract 7.6). */
export function claimsRequest(demandBase64Url?: string | null): string {
  const accessToken: Record<string, unknown> = { xms_cc: { values: ['cp1'] } };
  if (demandBase64Url) {
    try {
      const nbf = (JSON.parse(base64UrlDecode(demandBase64Url)) as { access_token?: { nbf?: unknown } }).access_token?.nbf;
      if (nbf !== undefined) accessToken.nbf = nbf;
    } catch {
      // Not a demand of the BlueDrive API: sign in without it.
    }
  }
  return JSON.stringify({ access_token: accessToken });
}

/** The claims an API asked for when it refused a revoked token (WWW-Authenticate: Bearer error="insufficient_claims", claims="…"). */
export function claimsFromChallenge(header: string | null | undefined): string | undefined {
  if (!header || !header.includes('insufficient_claims')) return undefined;
  return /claims="([^"]+)"/.exec(header)?.[1];
}

function toTokens(r: AuthSession.TokenResponse, previousRefresh?: string): BlueIdTokens {
  const expiresIn = r.expiresIn ?? 300;
  return {
    accessToken: r.accessToken,
    // BlueID rotates refresh tokens; keep the old one only if none came back.
    refreshToken: r.refreshToken ?? previousRefresh ?? '',
    accessExpiresAt: Date.now() + Math.max(30, expiresIn - 30) * 1000,
  };
}

/** The system browser to BlueID, back through the app's scheme, then the code for tokens (no client secret). */
export async function signInWithBlueId(cfg: BlueIdMobileConfig, demand?: string | null, twoSteps = false): Promise<BlueIdTokens> {
  const doc = await discovery(cfg.issuer).catch(() => {
    throw new BlueIdSignInError(t('login.blueIdFailed'));
  });
  const request = new AuthSession.AuthRequest({
    clientId: cfg.clientId,
    redirectUri: cfg.redirectUri,
    scopes: cfg.scopes.split(' ').filter(Boolean),
    usePKCE: true,
    codeChallengeMethod: AuthSession.CodeChallengeMethod.S256,
    extraParams: {
      resource: cfg.resource,
      claims: claimsRequest(demand),
      // Personal Vault (OD-013): sign in again now, with two steps (contract 4.2, 5.3.1).
      ...(twoSteps ? { acr_values: 'urn:blueid:acr:mfa', max_age: '0' } : {}),
    },
  });
  const result = await request.promptAsync(doc);
  if (result.type === 'cancel' || result.type === 'dismiss') throw new BlueIdSignInError(t('login.blueIdCancelled'));
  if (result.type !== 'success' || !result.params.code) {
    throw new BlueIdSignInError(result.type === 'error' && result.error?.description ? result.error.description : t('login.blueIdFailed'));
  }
  try {
    const tokens = await AuthSession.exchangeCodeAsync(
      {
        clientId: cfg.clientId,
        code: result.params.code,
        redirectUri: cfg.redirectUri,
        extraParams: { code_verifier: request.codeVerifier ?? '', resource: cfg.resource },
      },
      doc,
    );
    return toTokens(tokens);
  } catch (e) {
    // BlueID's own words when it refused; a connection that broke says nothing a person can use.
    throw new BlueIdSignInError(e instanceof AuthSession.TokenError && e.message ? e.message : t('login.blueIdFailed'));
  }
}

/** BlueID answered that the refresh token is no longer good (an OAuth error), unlike a request that never got through. */
export const isRefreshRefused = (e: unknown) => e instanceof AuthSession.TokenError;

/** One rotation at BlueID's token endpoint. Throws when the refresh token is no longer good (sign in again). */
export async function refreshWithBlueId(cfg: BlueIdMobileConfig, refreshToken: string): Promise<BlueIdTokens> {
  const doc = await discovery(cfg.issuer);
  const tokens = await AuthSession.refreshAsync({ clientId: cfg.clientId, refreshToken, extraParams: { resource: cfg.resource } }, doc);
  return toTokens(tokens, refreshToken);
}
