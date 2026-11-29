import type { ReactNode } from 'react'
import { ConfigProvider, theme as antdTheme } from 'antd'
import type { ThemePalette } from '@/api/sites'
import { themeVariables } from './siteLinks'

interface Props {
  palette: ThemePalette
  dark: boolean
  /** Right-to-left languages of the site (Arabic, Hebrew). */
  rtl?: boolean
  children: ReactNode
}

/** AntD components inside a site use the site's colours (and dark algorithm for dark themes). */
export default function SiteThemeScope({ palette, dark, rtl, children }: Props) {
  return (
    <ConfigProvider
      direction={rtl ? 'rtl' : 'ltr'}
      theme={{
        algorithm: dark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
        token: { colorPrimary: palette.primary, colorLink: palette.link, colorBgBase: palette.background, colorTextBase: palette.text },
      }}
    >
      <div className="bs-site" dir={rtl ? 'rtl' : 'ltr'} style={themeVariables(palette)}>
        {children}
      </div>
    </ConfigProvider>
  )
}
