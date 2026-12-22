import { Tabs } from 'antd'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'

/** Timeline | Albums, under the title of the Photos screens. */
export default function PhotoTabs({ active }: { active: 'timeline' | 'albums' }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  return (
    <Tabs
      activeKey={active}
      onChange={(k) => void navigate(k === 'albums' ? '/photos/albums' : '/photos')}
      items={[
        { key: 'timeline', label: t('photos.timeline') },
        { key: 'albums', label: t('photos.albums') },
      ]}
    />
  )
}
