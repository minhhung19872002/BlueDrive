import { useState } from 'react'
import { Checkbox, Modal, Space, Spin, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { showApiError } from '@/api/errors'
import { listRoles } from '@/api/roles'

/**
 * Never given by hand in BlueID mode: the administrator roles follow the BlueID app roles Drive.Admin / Site.Admin, and the
 * application roles belong to BlueID applications only (Site.Read.All / Site.ReadWrite.All / Lists.ReadWrite.All).
 */
const RESERVED = ['quan_tri', 'quan_tri_site', 'ung_dung_doc', 'ung_dung_ghi']

interface RoleAssignModalProps {
  open: boolean
  /** Whose roles: a person or a group (shown in the title, and keeps their loaded roles apart). */
  title: string
  load: () => Promise<string[]>
  save: (roleIds: string[]) => Promise<void>
  onClose: (saved: boolean) => void
}

/** BlueDrive roles of a BlueID person or group (step B3): the one thing about them that is decided in BlueDrive. */
export default function RoleAssignModal({ open, title, load, save, onClose }: RoleAssignModalProps) {
  const { t } = useTranslation()
  const roles = useQuery({ queryKey: ['roles', 'assignable'], queryFn: () => listRoles(), enabled: open })
  const current = useQuery({ queryKey: ['roles', 'assigned', title], queryFn: load, enabled: open, gcTime: 0 })
  // What the administrator ticked; null until they change something (the loaded roles are shown until then).
  const [picked, setPicked] = useState<string[] | null>(null)
  const [saving, setSaving] = useState(false)
  const checked = picked ?? current.data ?? []

  const close = (saved: boolean) => {
    setPicked(null)
    onClose(saved)
  }
  const assignable = (roles.data ?? []).filter((r) => !RESERVED.includes(r.code))
  const onOk = async () => {
    setSaving(true)
    try {
      await save(checked.filter((id) => assignable.some((r) => r.id === id)))
      close(true)
    } catch (error) {
      showApiError(error)
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal
      open={open}
      title={title}
      okText={t('common.save')}
      cancelText={t('common.cancel')}
      confirmLoading={saving}
      okButtonProps={{ disabled: current.isLoading || current.isError }}
      onOk={() => void onOk()}
      onCancel={() => close(false)}
      destroyOnHidden
    >
      {current.isLoading || roles.isLoading ? (
        <Spin />
      ) : (
        <Space orientation="vertical">
          <Typography.Text type="secondary">{t('blueId.rolesHint')}</Typography.Text>
          <Checkbox.Group value={checked} onChange={(v) => setPicked(v.map(String))}>
            <Space orientation="vertical">
              {assignable.map((r) => (
                <Checkbox key={r.id} value={r.id}>
                  {r.name}
                </Checkbox>
              ))}
            </Space>
          </Checkbox.Group>
        </Space>
      )}
    </Modal>
  )
}
