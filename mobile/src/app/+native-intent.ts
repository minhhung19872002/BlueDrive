/**
 * Addresses that open the app but are not screens of it. OD-203: another app shared something (expo-sharing opens the app with its own
 * address). BlueID's answer to the sign-in: the sign-in itself reads it. Android writes both with three slashes, the name in the path.
 */
export function redirectSystemPath({ path, initial }: { path: string; initial: boolean }): string | null {
  const name = /^[\w.+-]+:\/{1,3}([^/?#]+)/.exec(path)?.[1];
  if (name === 'expo-sharing') return '/share-in';
  // The screen that asked is still there and waits for the answer (sign-in, Personal Vault); only a restarted app needs one.
  if (name === 'oauth') return initial ? '/' : null;
  return path;
}
