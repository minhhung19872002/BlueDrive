import type { MenuProps } from 'antd'
import { BgColorsOutlined, CheckOutlined, TranslationOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { rememberLanguage, type AppLanguage } from '@/i18n'
import { useAppearance, type Appearance } from '@/stores/appearance'

/** Language and appearance: entries of the account menu in BlueDrive and in BlueSite. */
export function useDisplayMenu() {
  const { t, i18n } = useTranslation()
  const appearance = useAppearance((s) => s.choice)
  const setAppearance = useAppearance((s) => s.setChoice)
  const items: NonNullable<MenuProps['items']> = [
    {
      key: 'language',
      icon: <TranslationOutlined />,
      label: t('header.language'),
      children: [
        { key: 'lang:en', label: 'English' },
        { key: 'lang:vi', label: 'Tiếng Việt' },
      ],
    },
    {
      key: 'appearance',
      icon: <BgColorsOutlined />,
      label: t('header.appearance.title'),
      children: (['system', 'light', 'dark'] as const).map((a) => ({
        key: `look:${a}`,
        label: t(`header.appearance.${a}`),
        icon: appearance === a ? <CheckOutlined /> : <span className="bd-menu-icon-space" aria-hidden />,
      })),
    },
  ]
  /** Whether the key was one of these entries (then it is done). */
  const handle = (key: string): boolean => {
    if (key.startsWith('look:')) setAppearance(key.slice(5) as Appearance)
    else if (key.startsWith('lang:')) {
      const lang = key.slice(5) as AppLanguage
      rememberLanguage(lang)
      void i18n.changeLanguage(lang)
    } else return false
    return true
  }
  return { items, handle }
}
