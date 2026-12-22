import { useState } from 'react'
import { Form, Input, Modal } from 'antd'
import { useTranslation } from 'react-i18next'

interface Props {
  title: string
  okText: string
  initial?: string
  loading: boolean
  onClose: () => void
  onSubmit: (name: string) => void
}

export default function AlbumNameModal({ title, okText, initial = '', loading, onClose, onSubmit }: Props) {
  const { t } = useTranslation()
  const [name, setName] = useState(initial)
  const submit = () => name.trim() && onSubmit(name.trim())
  return (
    <Modal open title={title} okText={okText} onCancel={onClose} onOk={submit} okButtonProps={{ disabled: !name.trim(), loading }}>
      <Form layout="vertical">
        <Form.Item label={t('photos.albumName')} htmlFor="album-name" required>
          <Input id="album-name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} onPressEnter={submit} />
        </Form.Item>
      </Form>
    </Modal>
  )
}
