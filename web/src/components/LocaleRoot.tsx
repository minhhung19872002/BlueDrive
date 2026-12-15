import { useEffect, type ReactNode } from 'react'
import { ConfigProvider } from 'antd'
import enUS from 'antd/es/locale/en_US'
import antdVi from 'antd/es/locale/vi_VN'
import dayjs from 'dayjs'
import 'dayjs/locale/en'
import 'dayjs/locale/vi'
import localizedFormat from 'dayjs/plugin/localizedFormat'
import { useTranslation } from 'react-i18next'
import { useDarkMode } from '@/stores/appearance'
import { darkTheme, theme } from '@/theme'

// Locale-aware formats ('L', 'L LT', 'LL') used across the app, not only where a module happened to load the plugin.
dayjs.extend(localizedFormat)

// AntD 6 names the clear button of inputs from `global.clear`, which its Vietnamese pack lacks (the button would read "Clear").
const viVN = { ...antdVi, global: { ...antdVi.global, clear: 'Xóa' } }

/** AntD, dayjs and the page language follow the interface language (Vietnamese or English); AntD follows light / dark mode. */
export default function LocaleRoot({ children }: { children: ReactNode }) {
  const { i18n } = useTranslation()
  const lang = i18n.language === 'vi' ? 'vi' : 'en'
  const dark = useDarkMode()
  dayjs.locale(lang)
  useEffect(() => {
    document.documentElement.lang = lang
  }, [lang])
  return (
    <ConfigProvider locale={lang === 'en' ? enUS : viVN} theme={dark ? darkTheme : theme}>
      {children}
    </ConfigProvider>
  )
}
