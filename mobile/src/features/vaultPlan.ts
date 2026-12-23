/** Personal Vault on the phone (OD-013): decisions without the device, so they can be tested. */

/** Away from the app this long: the vault closes on this phone (OneDrive's default on phones). */
export const AWAY_MS = 3 * 60_000;

/** The person in a BlueID access token, or null when it can't be read. */
export function tokenPerson(token: string | null | undefined): string | null {
  const part = token?.split('.')[1];
  if (!part) return null;
  try {
    const b64 = part.replace(/-/g, '+').replace(/_/g, '/');
    const claims = JSON.parse(atob(b64 + '='.repeat((4 - (b64.length % 4)) % 4))) as { sub?: unknown };
    return typeof claims.sub === 'string' ? claims.sub : null;
  } catch {
    return null;
  }
}

/** Signing in again must be the same person: another one's vault, or their files, would open in this session. */
export const samePerson = (before: string | null | undefined, after: string): boolean => {
  const person = tokenPerson(before);
  return person !== null && person === tokenPerson(after);
};

/** Coming back to the app: whether the open vault must be closed. */
export const closesAfter = (awayMs: number) => awayMs >= AWAY_MS;
