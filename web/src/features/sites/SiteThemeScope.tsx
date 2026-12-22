import type { CSSProperties, ReactNode } from 'react'
import { ConfigProvider, theme as antdTheme } from 'antd'
import type { SiteFonts, ThemePalette } from '@/api/sites'
import { useSiteFonts } from './siteFonts'
import { themeVariables } from './siteLinks'

interface Props {
  palette: ThemePalette
  dark: boolean
  fonts?: SiteFonts | null
  /** Right-to-left languages of the site (Arabic, Hebrew). */
  rtl?: boolean
  children: ReactNode
}

/** AntD components inside a site use the site's colours (and dark algorithm for dark themes). */
export default function SiteThemeScope({ palette, dark, fonts, rtl, children }: Props) {
  const families = useSiteFonts(fonts)
  return (
    <ConfigProvider
      direction={rtl ? 'rtl' : 'ltr'}
      theme={{
        algorithm: dark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
        token: { colorPrimary: palette.primary, colorLink: palette.link, colorBgBase: palette.background, colorTextBase: palette.text, fontFamily: families.body },
      }}
    >
      <div className="bs-site" dir={rtl ? 'rtl' : 'ltr'} style={{ ...themeVariables(palette), fontFamily: families.body, '--site-heading-font': families.heading } as CSSProperties}>
        {children}
      </div>
    </ConfigProvider>
  )
}
