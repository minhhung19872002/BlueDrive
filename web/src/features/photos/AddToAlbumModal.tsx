import { useState } from 'react'
import { App, Form, Input, Modal, Select } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { addToAlbum, createAlbum, listAlbums } from '@/api/photoAlbums'
import { qk } from '@/api/queryKeys'
import { useApiMutation } from '@/hooks/useApiMutation'

const NEW = 'new'

/** Puts photos in one of my albums, or in a new one. */
export default function AddToAlbumModal({ fileIds, onClose, onDone }: { fileIds: string[]; onClose: () => void; onDone: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const albums = useQuery({ queryKey: qk.photoAlbums, queryFn: listAlbums })
  const mine = (albums.data ?? []).filter((a) => a.isMine)
  const [choice, setChoice] = useState<string | null>(null)
  const [name, setName] = useState('')
  const album = choice ?? (mine.length ? mine[0].id : NEW)
  const add = useApiMutation(async () => (album === NEW ? (await createAlbum(name, fileIds), 0) : addToAlbum(album, fileIds)), {
    invalidate: [qk.photoAlbums],
    onSuccess: (refused) => {
      if (refused > 0) void message.warning(t('photos.refused', { count: refused }))
      else void message.success(t('photos.added', { count: fileIds.length }))
      onDone()
    },
  })
  return (
    <Modal open title={t('photos.addToAlbum')} onCancel={onClose} onOk={() => add.mutate()} okText={t('photos.add')}
      okButtonProps={{ disabled: albums.isLoading || (album === NEW && !name.trim()), loading: add.isPending }}>
      <Form layout="vertical">
        <Form.Item label={t('photos.album')} htmlFor="album-choice">
          <Select id="album-choice" loading={albums.isLoading} value={albums.isLoading ? undefined : album} onChange={setChoice}
            options={[{ value: NEW, label: t('photos.newAlbum') }, ...mine.map((a) => ({ value: a.id, label: a.name }))]} />
        </Form.Item>
        {album === NEW && !albums.isLoading && (
          <Form.Item label={t('photos.albumName')} htmlFor="album-name" required>
            <Input id="album-name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
          </Form.Item>
        )}
      </Form>
    </Modal>
  )
}
