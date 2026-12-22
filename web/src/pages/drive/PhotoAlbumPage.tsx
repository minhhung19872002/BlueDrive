import { useMemo, useState } from 'react'
import { App, Breadcrumb, Button, Empty, Modal, Result, Space, Spin, Typography, type MenuProps } from 'antd'
import { DeleteOutlined, EditOutlined, MoreOutlined, ShareAltOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { getErrorMessage } from '@/api/errors'
import { deleteAlbum, getAlbum, removeFromAlbum, shareAlbum, updateAlbum, type PhotoAlbumDetail } from '@/api/photoAlbums'
import { qk } from '@/api/queryKeys'
import PageHeader from '@/components/PageHeader'
import { useDriveActions } from '@/features/drive/actions/useDriveActions'
import FitDropdown from '@/features/drive/components/FitDropdown'
import AlbumNameModal from '@/features/photos/AlbumNameModal'
import PhotoTile from '@/features/photos/PhotoTile'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { useApiMutation } from '@/hooks/useApiMutation'
import type { DriveItem } from '@/types/drive'

function ShareAlbumModal({ detail, onClose }: { detail: PhotoAlbumDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [people, setPeople] = useState<PrincipalValue[]>(detail.members.map((m) => ({ value: `user:${m.id}`, label: m.name })))
  const share = useApiMutation(() => shareAlbum(detail.album.id, people.map((p) => splitPrincipal(p.value).id)), {
    invalidate: [qk.photoAlbums],
    onSuccess: (refused) => {
      if (refused > 0) void message.warning(t('photos.refused', { count: refused }))
      else void message.success(t('photos.shareSaved'))
      onClose()
    },
  })
  return (
    <Modal open title={t('photos.shareAlbum')} onCancel={onClose} onOk={() => share.mutate()} okText={t('common.save')} okButtonProps={{ loading: share.isPending, disabled: people.length > 20 }}>
      <Typography.Paragraph type="secondary">{t('photos.shareHint')}</Typography.Paragraph>
      <PrincipalSelect multiple types={['user']} value={people} onChange={setPeople} placeholder={t('photos.people')} />
    </Modal>
  )
}

/** One album (OD-010): its photos, and for its owner the name, cover, people and what is in it. */
export default function PhotoAlbumPage() {
  const { t } = useTranslation()
  const { modal } = App.useApp()
  const navigate = useNavigate()
  const { id = '' } = useParams()
  const [dialog, setDialog] = useState<'rename' | 'share' | null>(null)
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set())
  const album = useQuery({ queryKey: [...qk.photoAlbums, id], queryFn: () => getAlbum(id) })
  const photos = useMemo(() => album.data?.photos ?? [], [album.data])
  const actions = useDriveActions({ siblingFileIds: useMemo(() => photos.map((p) => p.item.id), [photos]) })
  const invalidate = [qk.photoAlbums]
  const rename = useApiMutation((name: string) => updateAlbum(id, { name }), { invalidate, onSuccess: () => setDialog(null) })
  const cover = useApiMutation((fileId: string) => updateAlbum(id, { coverFileId: fileId }), { invalidate, successMessage: t('photos.coverSet') })
  const take = useApiMutation((ids: string[]) => removeFromAlbum(id, ids), { invalidate, successMessage: t('photos.removed'), onSuccess: () => setSelected(new Set()) })
  const remove = useApiMutation(() => deleteAlbum(id), {
    successMessage: t('photos.albumDeleted'),
    onSuccess: () => void navigate('/photos/albums', { replace: true }),
    invalidate,
  })
  if (album.isError) return <Result status="warning" title={t('viewer.loadFailed')} subTitle={getErrorMessage(album.error)} extra={<Link to="/photos/albums">{t('photos.albums')}</Link>} />
  if (!album.data) return <Spin style={{ display: 'block', margin: '48px auto' }} />
  const { isMine, name, ownerName, count } = album.data.album
  const picked = photos.filter((p) => selected.has(p.item.id)).map((p) => p.item)

  const menuOf = (items: DriveItem[]): MenuProps => ({
    items: isMine
      ? [
          ...(items.length === 1 ? [{ key: 'album-cover', label: t('photos.setCover') }] : []),
          { key: 'album-remove', label: t('photos.removeFromAlbum') },
          { type: 'divider' as const },
          ...(actions.menuItems(items) ?? []),
        ]
      : actions.menuItems(items),
    onClick: ({ key, domEvent }) => {
      domEvent.stopPropagation()
      if (key === 'album-cover') cover.mutate(items[0].id)
      else if (key === 'album-remove') take.mutate(items.map((i) => i.id))
      else actions.run(key, items)
    },
  })

  return (
    <>
      <Breadcrumb style={{ marginBottom: 8 }} items={[{ title: <Link to="/photos">{t('menu.photos')}</Link> }, { title: <Link to="/photos/albums">{t('photos.albums')}</Link> }, { title: name }]} />
      <PageHeader
        title={name}
        description={isMine ? t('photos.count', { count }) : `${t('photos.count', { count })} · ${ownerName}`}
        extra={
          isMine && (
            <Space wrap>
              <Button type="primary" icon={<ShareAltOutlined />} onClick={() => setDialog('share')}>{t('photos.share')}</Button>
              <Button icon={<EditOutlined />} onClick={() => setDialog('rename')}>{t('photos.rename')}</Button>
              <Button danger icon={<DeleteOutlined />} loading={remove.isPending}
                onClick={() => void modal.confirm({ title: t('photos.deleteAlbum'), content: t('photos.deleteAlbumHint'), okText: t('photos.deleteAlbum'), okButtonProps: { danger: true }, onOk: () => remove.mutate() })}>
                {t('photos.deleteAlbum')}
              </Button>
            </Space>
          )
        }
      />
      {picked.length > 0 && (
        <div className="bd-photo-bar">
          <Typography.Text strong>{t('photos.selected', { count: picked.length })}</Typography.Text>
          <FitDropdown menu={menuOf(picked)} align="left">
            <Button icon={<MoreOutlined />}>{t('common.actions')}</Button>
          </FitDropdown>
          <Button type="text" onClick={() => setSelected(new Set())}>{t('photos.clear')}</Button>
        </div>
      )}
      {photos.length === 0 ? (
        <Empty description={isMine ? t('photos.albumEmpty') : t('photos.albumEmptyShared')} style={{ padding: '48px 0' }}>
          {isMine && <Link to="/photos"><Button>{t('photos.pick')}</Button></Link>}
        </Empty>
      ) : (
        <div className="bd-photo-grid" role="list">
          {photos.map((p) => (
            <PhotoTile key={p.item.id} photo={p} menu={menuOf([p.item])} onOpen={() => actions.open(p.item)} selected={selected.has(p.item.id)}
              onSelect={(on) => {
                const next = new Set(selected)
                if (on) next.add(p.item.id)
                else next.delete(p.item.id)
                setSelected(next)
              }} />
          ))}
        </div>
      )}
      {dialog === 'rename' && <AlbumNameModal title={t('photos.rename')} okText={t('common.save')} initial={name} loading={rename.isPending} onClose={() => setDialog(null)} onSubmit={(n) => rename.mutate(n)} />}
      {dialog === 'share' && <ShareAlbumModal detail={album.data} onClose={() => setDialog(null)} />}
      {actions.dialogs}
    </>
  )
}
