/** What the server said about a file kept offline (OD-198). No imports: tests/offlinePlan.test.mjs runs it without the app. */
export type OfflineAnswer =
  | { kind: 'file'; versionId: string | undefined; canDownload: boolean; blocked: boolean; deleted: boolean }
  | { kind: 'error'; status: number; code?: string };

export type OfflineStep = 'keep' | 'refresh' | 'remove';

/**
 * A copy stays while the person may download the file, follows its current version, and goes when the file or the access is gone.
 * Anything that says nothing about the file itself — no network, a server error, outside the allowed networks, no licence — keeps it.
 */
export function offlineStep(savedVersionId: string, answer: OfflineAnswer): OfflineStep {
  if (answer.kind === 'error') return answer.status === 404 || (answer.status === 403 && !answer.code) ? 'remove' : 'keep';
  if (answer.deleted || answer.blocked || !answer.canDownload) return 'remove';
  return answer.versionId && answer.versionId !== savedVersionId ? 'refresh' : 'keep';
}
