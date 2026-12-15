import { theme as antdTheme, type ThemeConfig } from 'antd'

export const PRIMARY_COLOR = '#0b5394'

export const FONT_FAMILY =
  "'Be Vietnam Pro', 'Segoe UI', Roboto, 'Noto Sans', 'Helvetica Neue', Arial, sans-serif"

export const theme: ThemeConfig = {
  token: {
    colorPrimary: PRIMARY_COLOR,
    colorInfo: PRIMARY_COLOR,
    colorLink: PRIMARY_COLOR,
    fontFamily: FONT_FAMILY,
    borderRadius: 6,
    // WCAG 2.1 AA contrast (4.5:1) on white and on the light body background: AntD's defaults (45 % / 25 % black) fall below it.
    colorTextSecondary: 'rgba(0, 0, 0, 0.62)',
    colorTextDescription: 'rgba(0, 0, 0, 0.62)',
    colorTextPlaceholder: 'rgba(0, 0, 0, 0.55)',
  },
  components: {
    Layout: {
      headerBg: '#ffffff',
      headerHeight: 64,
      headerPadding: '0 16px',
      siderBg: '#ffffff',
      bodyBg: '#f5f7fa',
    },
  },
}

/** OD-020: dark mode. AntD's dark algorithm; the brand blue lightened so links and primary buttons keep their contrast on dark grey. */
export const darkTheme: ThemeConfig = {
  algorithm: antdTheme.darkAlgorithm,
  token: {
    colorPrimary: '#3b82c4',
    colorInfo: '#3b82c4',
    colorLink: '#6ea8e0',
    fontFamily: FONT_FAMILY,
    borderRadius: 6,
  },
  components: {
    Layout: {
      headerBg: '#1f1f1f',
      headerHeight: 64,
      headerPadding: '0 16px',
      siderBg: '#1f1f1f',
      bodyBg: '#141414',
    },
  },
}
