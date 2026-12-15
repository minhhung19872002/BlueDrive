import { Card, Flex, Segmented, Select, Typography } from 'antd'
import { DeleteOutlined, DesktopOutlined, DownloadOutlined, PieChartOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { rememberLanguage, type AppLanguage } from '@/i18n'
import { useAppearance, type Appearance } from '@/stores/appearance'

/** OneDrive's settings page (OD-016): look, language and the other personal settings pages in one place. */
export default function PreferencesCard() {
  const { t, i18n } = useTranslation()
  const appearance = useAppearance((s) => s.choice)
  const setAppearance = useAppearance((s) => s.setChoice)
  const language = (i18n.resolvedLanguage ?? i18n.language).startsWith('vi') ? 'vi' : 'en'
  const links = [
    { to: '/storage', icon: <PieChartOutlined />, label: t('profile.preferences.storage') },
    { to: '/trash', icon: <DeleteOutlined />, label: t('profile.preferences.trash') },
    { to: '/devices', icon: <DesktopOutlined />, label: t('header.myDevices') },
    { to: '/desktop-app', icon: <DownloadOutlined />, label: t('header.desktopApp') },
  ]
  return (
    <Card title={t('profile.preferences.title')} style={{ marginTop: 16 }}>
      <Flex vertical gap={12}>
        <Flex vertical gap={4}>
          <Typography.Text id="pref-look">{t('header.appearance.title')}</Typography.Text>
          <Segmented<Appearance>
            aria-labelledby="pref-look"
            value={appearance}
            onChange={setAppearance}
            options={(['system', 'light', 'dark'] as const).map((a) => ({ value: a, label: t(`header.appearance.${a}`) }))}
            block
          />
        </Flex>
        <Flex vertical gap={4}>
          <Typography.Text id="pref-language">{t('header.language')}</Typography.Text>
          <Select<AppLanguage>
            aria-labelledby="pref-language"
            value={language}
            onChange={(lang) => {
              rememberLanguage(lang)
              void i18n.changeLanguage(lang)
            }}
            options={[
              { value: 'en', label: 'English' },
              { value: 'vi', label: 'Tiếng Việt' },
            ]}
          />
        </Flex>
        <Flex vertical gap={4}>
          <Typography.Text type="secondary">{t('profile.preferences.more')}</Typography.Text>
          {links.map((l) => (
            <Link key={l.to} to={l.to}>
              <Flex gap={8} align="center">
                {l.icon}
                <span>{l.label}</span>
              </Flex>
            </Link>
          ))}
        </Flex>
      </Flex>
    </Card>
  )
}
