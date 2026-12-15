import { Button, Typography } from 'antd'
import { MoreOutlined, PushpinFilled } from '@ant-design/icons'
import type { MenuProps } from 'antd'
import { useTranslation } from 'react-i18next'
import type { DriveItem } from '@/types/drive'
import { formatDateTime } from '@/utils/format'
import FitDropdown from '../components/FitDropdown'
import Thumbnail from '../components/Thumbnail'

interface Props {
  items: DriveItem[]
  onOpen: (item: DriveItem) => void
  menu: (item: DriveItem) => MenuProps
}

/** SharePoint's pinned items (SP-177): up to three cards above the folder's list. */
export default function PinnedStrip({ items, onOpen, menu }: Props) {
  const { t } = useTranslation()
  if (items.length === 0) return null
  return (
    <section className="bd-pinned" aria-label={t('drive.pin.section')}>
      {items.map((item) => (
        <div key={`${item.type}:${item.id}`} className="bd-pinned-card">
          <button type="button" className="bd-pinned-open" onClick={() => onOpen(item)} aria-label={item.name}>
            <span className="bd-pinned-thumb">
              <Thumbnail item={item} iconSize={40} />
            </span>
            <span className="bd-pinned-text">
              <Typography.Text strong ellipsis style={{ maxWidth: '100%' }}>
                <PushpinFilled className="bd-pinned-icon" aria-hidden /> {item.name}
              </Typography.Text>
              <Typography.Text type="secondary" ellipsis style={{ fontSize: 12, maxWidth: '100%' }}>
                {item.updatedAt || item.createdAt ? formatDateTime(item.updatedAt ?? item.createdAt) : ''}
              </Typography.Text>
            </span>
          </button>
          <FitDropdown menu={menu(item)}>
            <Button type="text" size="small" icon={<MoreOutlined />} aria-label={t('common.actions')} className="bd-pinned-menu" />
          </FitDropdown>
        </div>
      ))}
    </section>
  )
}
