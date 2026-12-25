/**
 * The web signs in through BlueID via the BlueDrive server (backend-for-frontend, docs/chuyen-sang-blueid.md 3.3): the browser holds only
 * an HttpOnly session cookie, never a token.
 */
let directoryUrl: string | undefined

/**
 * Which address the browser is at. BlueSite may have its own: a common one (`root`, only to sign in) and one per organisation (`site`);
 * `moved` is a name the organisation changed, `unknown` nobody's.
 */
export type HostKind = 'drive' | 'root' | 'site' | 'moved' | 'unknown'

let host: { kind: HostKind; siteUrl?: string; driveUrl?: string } = { kind: 'drive' }

export const hostKind = () => host.kind
/** The organisation's current address, when this one is `moved`. */
export const movedTo = () => host.siteUrl
/** BlueDrive's own address, seen from BlueSite's. */
export const driveUrl = () => host.driveUrl ?? window.location.origin

/**
 * People, groups and units are managed at BlueID — the admin screens of BlueDrive only show them, and link here.
 * Only an https address is ever used as a link.
 */
export const blueIdDirectoryUrl = (): string | undefined => (directoryUrl?.startsWith('https://') ? directoryUrl : undefined)

/** Every cookie-authenticated write carries it: a cross-site form or image cannot add a custom header. */
export const CSRF_HEADER = 'X-BlueDrive-Csrf'

/** Asked once before the app renders: where people, groups and units are managed, and which address this is. */
export async function loadIdentity(): Promise<void> {
  try {
    const res = await fetch('/api/v1/auth/mode')
    if (!res.ok) return
    const mode = (await res.json()) as { directoryUrl?: string; host?: HostKind; siteUrl?: string | null; driveUrl?: string | null }
    directoryUrl = mode.directoryUrl
    host = { kind: mode.host ?? 'drive', siteUrl: mode.siteUrl ?? undefined, driveUrl: mode.driveUrl ?? undefined }
  } catch {
    // The API is unreachable: the first API call shows the error.
  }
}

/** The claims an API asked for when it refused a revoked token (WWW-Authenticate: Bearer error="insufficient_claims", claims="…"). */
export function claimsFromChallenge(header: string | null | undefined): string | undefined {
  if (!header || !header.includes('insufficient_claims')) return undefined
  return /claims="([^"]+)"/.exec(header)?.[1]
}

let leaving = false
let signInHere: ((claims?: string) => void) | null = null

/**
 * A page that must not leave its origin (the file picker: BlueID's Cross-Origin-Opener-Policy would cut it from its opener) handles
 * sign-in itself — in a window of its own. Returns the function that removes the handler.
 */
export function handleSignInHere(handler: (claims?: string) => void): () => void {
  signInHere = handler
  return () => {
    if (signInHere === handler) signInHere = null
  }
}

/** Channel on which the sign-in window tells the pages of this origin that the session exists (works across opener-less windows). */
export const SIGNED_IN_CHANNEL = 'bluedrive.auth'

/** The URL of a sign-in that ends on `/auth/done` (which announces itself on SIGNED_IN_CHANNEL and closes). */
export const popupSignInUrl = (claims?: string) => {
  const query = new URLSearchParams({ returnUrl: '/auth/done' })
  if (claims) query.set('claims', claims)
  return `/api/v1/auth/signin?${query.toString()}`
}

/** To BlueID (through the BFF), back to the current page afterwards. */
export function bffSignIn(claims?: string): void {
  if (signInHere) {
    signInHere(claims)
    return
  }
  if (leaving) return
  leaving = true
  const returnUrl = `${window.location.pathname}${window.location.search}`
  const query = new URLSearchParams({ returnUrl: returnUrl.startsWith('/login') ? '/' : returnUrl })
  if (claims) query.set('claims', claims)
  window.location.assign(`/api/v1/auth/signin?${query.toString()}`)
}

/** Ends the BlueDrive session and the BlueID one (RP-initiated logout with id_token_hint, sent by the server). */
export function bffSignOut(): void {
  leaving = true
  window.location.assign('/api/v1/auth/signout')
}
