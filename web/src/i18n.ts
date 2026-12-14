import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import vi from './locales/vi.json'
import viCollab from './locales/vi.collab.json'
import viOps from './locales/vi.ops.json'
import viSites from './locales/vi.sites.json'
import en from './locales/en.json'
import enCollab from './locales/en.collab.json'
import enOps from './locales/en.ops.json'
import enSites from './locales/en.sites.json'

type Dict = { [key: string]: string | Dict }

/** Feature areas keep their strings in separate files (collab = office/versions/discussion/search, ops = monitoring/dashboards/operations, sites = BlueSite). */
function deepMerge(...sources: Dict[]): Dict {
  const out: Dict = {}
  for (const src of sources) {
    for (const [key, value] of Object.entries(src)) {
      const current = out[key]
      out[key] =
        typeof value === 'object' && typeof current === 'object' ? deepMerge(current, value) : value
    }
  }
  return out
}

export const LANGUAGES = ['en', 'vi'] as const
export type AppLanguage = (typeof LANGUAGES)[number]
const STORAGE_KEY = 'bd.language'

/** The person's choice; otherwise English (Vietnamese is offered in the language menu, never picked from the browser). */
export function initialLanguage(): AppLanguage {
  const stored = typeof localStorage !== 'undefined' ? localStorage.getItem(STORAGE_KEY) : null
  return stored === 'en' || stored === 'vi' ? stored : 'en'
}

export function rememberLanguage(lang: AppLanguage) {
  localStorage.setItem(STORAGE_KEY, lang)
}

void i18n.use(initReactI18next).init({
  resources: {
    vi: { translation: deepMerge(vi as Dict, viCollab as Dict, viOps as Dict, viSites as Dict) },
    en: { translation: deepMerge(en as Dict, enCollab as Dict, enOps as Dict, enSites as Dict) },
  },
  lng: initialLanguage(),
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
})

export default i18n
