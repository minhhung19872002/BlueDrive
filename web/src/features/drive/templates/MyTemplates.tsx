import { useState } from 'react'
import { Button, Empty, Input, Modal, Radio, Space, Typography } from 'antd'
import { DeleteOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { createFromTemplate, deleteTemplate, listTemplates } from '@/api/libraries'
import SimpleList from '@/components/SimpleList'
import { useApiMutation } from '@/hooks/useApiMutation'
import type { DriveTarget } from '@/types/drive'
import FileTypeIcon from '../components/FileTypeIcon'
import { defaultLibraryId, templatesKey } from './templateLibrary'

/** Pick one of My files' templates and name the new file (OD-033). */
export default function TemplatePickerModal({ target, onClose }: { target: DriveTarget; onClose: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [picked, setPicked] = useState<string | null>(null)
  const [name, setName] = useState('')
  const templates = useQuery({
    queryKey: templatesKey(target.workspaceId),
    queryFn: async () => {
      const libraryId = await defaultLibraryId(target.workspaceId)
      return { libraryId, items: await listTemplates(target.workspaceId, libraryId) }
    },
  })
  const libraryId = templates.data?.libraryId
  const items = templates.data?.items ?? []
  const create = useApiMutation(() => createFromTemplate(target.workspaceId, libraryId!, picked!, target.folderId, name), {
    invalidate: [['drive']],
    successMessage: t('library.createdFromTemplate'),
    onSuccess: (r) => {
      onClose()
      navigate(`/files/${r.fileId}`)
    },
  })
  const remove = useApiMutation((id: string) => deleteTemplate(target.workspaceId, libraryId!, id), {
    invalidate: [templatesKey(target.workspaceId)],
    successMessage: t('myTemplates.removed'),
  })
  return (
    <Modal
      open
      title={t('myTemplates.title')}
      okText={t('myTemplates.create')}
      okButtonProps={{ disabled: !picked || !name.trim(), loading: create.isPending }}
      onOk={() => create.mutate(undefined)}
      onCancel={onClose}
      destroyOnHidden
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        {items.length === 0 && !templates.isLoading ? (
          <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('myTemplates.empty')} />
        ) : (
          <Radio.Group
            value={picked}
            onChange={(e) => {
              const tp = items.find((x) => x.id === e.target.value)
              setPicked(e.target.value as string)
              if (tp) setName(tp.name)
            }}
            style={{ width: '100%' }}
          >
            <SimpleList
              loading={templates.isLoading}
              dataSource={items}
              renderItem={(tp) => (
                <SimpleList.Item
                  actions={[
                    <Button
                      key="remove"
                      type="text"
                      size="small"
                      icon={<DeleteOutlined />}
                      aria-label={t('myTemplates.remove', { name: tp.name })}
                      loading={remove.isPending && remove.variables === tp.id}
                      onClick={() => remove.mutate(tp.id)}
                    />,
                  ]}
                >
                  <Radio value={tp.id}>
                    <Space size={8}>
                      <FileTypeIcon type="file" extension={tp.extension} size={18} />
                      <Typography.Text ellipsis={{ tooltip: tp.name }} style={{ maxWidth: 'min(300px, calc(100vw - 180px))' }}>
                        {tp.name}
                      </Typography.Text>
                    </Space>
                  </Radio>
                </SimpleList.Item>
              )}
            />
          </Radio.Group>
        )}
        {picked && <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={255} aria-label={t('library.fileName')} />}
      </Space>
    </Modal>
  )
}
