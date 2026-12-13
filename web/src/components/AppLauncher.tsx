import { useState } from 'react'
import { Avatar, Button, Popover, Typography } from 'antd'
import { AppstoreOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { qk } from '@/api/queryKeys'
import { getLauncherTiles } from '@/api/system'

/**
 * App launcher with the organization's custom tiles from BlueAdmin (P-DRIVE-15). Nothing shows when there are no tiles or they cannot
 * be read (guest, BlueAdmin down): the header is never blocked by it.
 */
export default function AppLauncher() {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const tiles = useQuery({
    queryKey: qk.launcherTiles,
    queryFn: getLauncherTiles,
    staleTime: 60 * 60_000,
    retry: false,
  })
  const items = tiles.data ?? []
  if (items.length === 0) return null

  const content = (
    <nav aria-label={t('header.apps')} className="bd-app-launcher">
      <ul>
        {items.map((tile) => (
          <li key={tile.id}>
            <a href={tile.url} target="_blank" rel="noopener noreferrer" title={tile.description ?? undefined} onClick={() => setOpen(false)}>
              {tile.iconUrl ? (
                <Avatar shape="square" size={40} src={tile.iconUrl} alt="" />
              ) : (
                <Avatar shape="square" size={40} aria-hidden>
                  {tile.name.trim().charAt(0).toUpperCase()}
                </Avatar>
              )}
              <Typography.Text ellipsis className="bd-app-launcher-name">
                {tile.name}
              </Typography.Text>
            </a>
          </li>
        ))}
      </ul>
    </nav>
  )

  return (
    <Popover content={content} title={t('header.apps')} trigger="click" open={open} onOpenChange={setOpen} placement="bottomRight">
      <Button type="text" icon={<AppstoreOutlined aria-hidden />} aria-label={t('header.apps')} aria-expanded={open} />
    </Popover>
  )
}
