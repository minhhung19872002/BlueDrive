import { Button, Checkbox, type MenuProps } from 'antd'
import { MoreOutlined, PlayCircleFilled } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { Photo } from '@/api/drive'
import FitDropdown from '@/features/drive/components/FitDropdown'
import Thumbnail from '@/features/drive/components/Thumbnail'

const duration = (seconds: number) => {
  const s = Math.round(seconds)
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

interface Props {
  photo: Photo
  menu: MenuProps
  onOpen: () => void
  selected?: boolean
  /** Without it the photo can't be selected. */
  onSelect?: (selected: boolean) => void
}

/** A photo or video of the timeline or of an album. */
export default function PhotoTile({ photo, menu, onOpen, selected = false, onSelect }: Props) {
  const { t } = useTranslation()
  const { item } = photo
  return (
    <div role="listitem" className={`bd-tile bd-photo ${selected ? 'bd-tile-selected' : ''}`} title={item.name}>
      {onSelect && <Checkbox className="bd-tile-check" checked={selected} aria-label={item.name} onChange={(e) => onSelect(e.target.checked)} />}
      <span className="bd-row-actions bd-tile-menu">
        <FitDropdown menu={menu}>
          <Button type="text" size="small" icon={<MoreOutlined />} aria-label={t('common.actions')} />
        </FitDropdown>
      </span>
      <button type="button" className="bd-photo-open" onClick={onOpen} aria-label={item.name}>
        <Thumbnail item={item} />
        {item.mediaType === 'video' && (
          <span className="bd-photo-video">
            <PlayCircleFilled /> {photo.durationSeconds ? duration(photo.durationSeconds) : null}
          </span>
        )}
      </button>
    </div>
  )
}
