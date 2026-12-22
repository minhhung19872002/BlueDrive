import { useState } from 'react'
import { Button, Empty, Result, Spin, Typography } from 'antd'
import { PictureOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { getErrorMessage } from '@/api/errors'
import { createAlbum, listAlbums } from '@/api/photoAlbums'
import { qk } from '@/api/queryKeys'
import PageHeader from '@/components/PageHeader'
import AlbumNameModal from '@/features/photos/AlbumNameModal'
import PhotoTabs from '@/features/photos/PhotoTabs'
import { useApiMutation } from '@/hooks/useApiMutation'

/** "Albums" (OD-010): my albums and those shared with me. */
export default function PhotoAlbumsPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [naming, setNaming] = useState(false)
  const albums = useQuery({ queryKey: qk.photoAlbums, queryFn: listAlbums })
  const create = useApiMutation((name: string) => createAlbum(name, []), {
    invalidate: [qk.photoAlbums],
    onSuccess: (id) => void navigate(`/photos/albums/${id}`),
  })
  return (
    <>
      <PageHeader title={t('menu.photos')} description={t('photos.albumsHint')}
        extra={<Button type="primary" icon={<PlusOutlined />} onClick={() => setNaming(true)}>{t('photos.newAlbum')}</Button>} />
      <PhotoTabs active="albums" />
      {albums.isError ? (
        <Result status="warning" title={t('viewer.loadFailed')} subTitle={getErrorMessage(albums.error)} />
      ) : albums.isLoading ? (
        <Spin style={{ display: 'block', margin: '48px auto' }} />
      ) : !albums.data?.length ? (
        <Empty description={t('photos.noAlbums')} style={{ padding: '48px 0' }} />
      ) : (
        <ul className="bd-album-grid">
          {albums.data.map((a) => (
            <li key={a.id}>
              <Link to={`/photos/albums/${a.id}`} className="bd-album">
                <span className="bd-album-cover">{a.coverUrl ? <img src={a.coverUrl} alt="" loading="lazy" /> : <PictureOutlined />}</span>
                <Typography.Text strong ellipsis>{a.name}</Typography.Text>
                <Typography.Text type="secondary" ellipsis>
                  {[t('photos.count', { count: a.count }), a.isMine ? a.sharedWith > 0 && t('photos.sharedWith', { count: a.sharedWith }) : a.ownerName].filter(Boolean).join(' · ')}
                </Typography.Text>
              </Link>
            </li>
          ))}
        </ul>
      )}
      {naming && <AlbumNameModal title={t('photos.newAlbum')} okText={t('photos.create')} loading={create.isPending} onClose={() => setNaming(false)} onSubmit={(n) => create.mutate(n)} />}
    </>
  )
}
