/**
 * How the web signs in (docs/chuyen-sang-blueid.md, step B1): "local" — built-in sign-in, tokens in the browser; "bff" — BlueID through
 * the BlueDrive server (backend-for-frontend): the browser holds only an HttpOnly session cookie, never a token.
 */
export type IdentityMode = 'local' | 'bff'

let mode: IdentityMode = 'local'
let directoryUrl: string | undefined

export const isBff = (): boolean => mode === 'bff'

/**
 * BlueID mode (step B3): people, groups and units are managed at BlueID — the admin screens of BlueDrive only show them, and link here.
 * Only an https address is ever used as a link.
 */
export const blueIdDirectoryUrl = (): string | undefined => (directoryUrl?.startsWith('https://') ? directoryUrl : undefined)

/** Every cookie-authenticated write carries it: a cross-site form or image cannot add a custom header. */
export const CSRF_HEADER = 'X-BlueDrive-Csrf'

/** Asked once before the app renders. */
export async function loadIdentityMode(): Promise<void> {
  try {
    const res = await fetch('/api/v1/auth/mode')
    if (res.ok) {
      const body = (await res.json()) as { mode?: string; directoryUrl?: string }
      mode = body.mode === 'bff' ? 'bff' : 'local'
      directoryUrl = body.directoryUrl
    }
  } catch {
    // The API is unreachable: the login page shows the error of its first call.
  }
}

/** The claims an API asked for when it refused a revoked token (WWW-Authenticate: Bearer error="insufficient_claims", claims="…"). */
export function claimsFromChallenge(header: string | null | undefined): string | undefined {
  if (!header || !header.includes('insufficient_claims')) return undefined
  return /claims="([^"]+)"/.exec(header)?.[1]
}

let leaving = false

/** To BlueID (through the BFF), back to the current page afterwards. */
export function bffSignIn(claims?: string): void {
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
