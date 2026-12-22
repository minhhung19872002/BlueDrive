/** OD-203: another app shared something with BlueDrive (expo-sharing opens the app with its own address). Other links pass unchanged. */
export function redirectSystemPath({ path }: { path: string; initial: boolean }): string {
  try {
    if (new URL(path).hostname === 'expo-sharing') return '/share-in';
  } catch {
    // Not a full address: a path of the app.
  }
  return path;
}
