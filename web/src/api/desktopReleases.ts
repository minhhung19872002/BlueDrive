export interface ReleaseFile {
  file: string
  size: number
  sha256: string
}

export interface ChannelRelease {
  version: string
  publishedAt: string | null
  runtime: string
  minimumOs: string
  setup: ReleaseFile | null
  msix: ReleaseFile | null
  /** BlueDrive.pkg for macOS (Apple silicon, full sync mode). */
  macos?: ReleaseFile | null
  /** Linux x64: AppImage (updates itself) and .deb. */
  linux?: { appimage: ReleaseFile | null; deb: ReleaseFile | null } | null
  notes: string | null
}

export interface ReleasesSummary {
  product: string
  channels: Partial<Record<'stable' | 'beta', ChannelRelease>>
}

export const DESKTOP_DOWNLOADS = '/downloads/desktop/'

/** releases.json written by the release pipeline (scripts/sync-desktop-downloads.sh); none yet → empty. */
export async function getDesktopReleases(): Promise<ReleasesSummary> {
  const res = await fetch(`${DESKTOP_DOWNLOADS}releases.json`, { cache: 'no-cache' })
  if (res.status === 404) return { product: 'BlueDrive Desktop', channels: {} }
  if (!res.ok) throw new Error(String(res.status))
  return (await res.json()) as ReleasesSummary
}

/** The desktop app answers "Sync" links from 1.0.0-beta.5 on; the button would do nothing for a server that only offers older versions. */
export function opensSyncLinks(version: string): boolean {
  const m = /^(\d+)\.(\d+)\.(\d+)(?:-beta\.(\d+))?$/.exec(version)
  if (!m) return false
  if (Number(m[1]) !== 1 || Number(m[2]) !== 0 || Number(m[3]) !== 0) return Number(m[1]) >= 1
  return m[4] === undefined || Number(m[4]) >= 5
}
