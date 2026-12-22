import { useEffect } from 'react'
import type { SiteFontPackage, SiteFonts } from '@/api/sites'
import { FONT_FAMILY } from '@/theme'

const SERIF = "Georgia, Cambria, 'Noto Serif', 'Times New Roman', serif"

/**
 * Built-in font packages of a site (SP-025); the codes are the server's `SiteFonts.Packages`. Fonts of the devices only: nothing to
 * download, and all of them have the Vietnamese letters.
 */
export const FONT_PACKAGES: Record<SiteFontPackage, { heading: string; body: string }> = {
  default: { heading: FONT_FAMILY, body: FONT_FAMILY },
  serif_headings: { heading: SERIF, body: FONT_FAMILY },
  serif: { heading: SERIF, body: SERIF },
  modern: { heading: "'Segoe UI', Roboto, 'Helvetica Neue', 'Noto Sans', sans-serif", body: "'Segoe UI', Roboto, 'Helvetica Neue', 'Noto Sans', sans-serif" },
  classic: { heading: "Arial, Helvetica, 'Noto Sans', sans-serif", body: "Arial, Helvetica, 'Noto Sans', sans-serif" },
  wide: { heading: "Verdana, 'DejaVu Sans', 'Noto Sans', sans-serif", body: "Verdana, 'DejaVu Sans', 'Noto Sans', sans-serif" },
  technical: { heading: "Consolas, 'Cascadia Mono', 'Noto Sans Mono', monospace", body: FONT_FAMILY },
}

const familyOf = (fileId: string) => `site-font-${fileId}`

/** The font families of a site; an organisation font comes first, the package's font shows until (or unless) it loads. */
export function fontFamilies(fonts: SiteFonts | null | undefined): { heading: string; body: string } {
  const set = FONT_PACKAGES[fonts?.package ?? 'default'] ?? FONT_PACKAGES.default
  const own = (fileId: string | null | undefined, rest: string) => (fileId ? `'${familyOf(fileId)}', ${rest}` : rest)
  return { heading: own(fonts?.headingFileId, set.heading), body: own(fonts?.bodyFileId, set.body) }
}

/** Font files already asked for in this tab: every read of a site gives them a new short-lived address. */
const asked = new Set<string>()

function load(fileId: string | null | undefined, url: string | null | undefined) {
  if (!fileId || !url || asked.has(fileId) || typeof FontFace === 'undefined') return
  asked.add(fileId)
  new FontFace(familyOf(fileId), `url("${url}")`, { display: 'swap', weight: '100 900' }).load().then(
    // `add` is missing from TypeScript's FontFaceSet without the DOM.Iterable library.
    (f) => void (document.fonts as unknown as Set<FontFace>).add(f),
    () => asked.delete(fileId), // an expired address or a broken file: the package's font stays, the next visit tries again
  )
}

export function useSiteFonts(fonts: SiteFonts | null | undefined) {
  useEffect(() => {
    load(fonts?.headingFileId, fonts?.headingUrl)
    load(fonts?.bodyFileId, fonts?.bodyUrl)
  }, [fonts])
  return fontFamilies(fonts)
}
