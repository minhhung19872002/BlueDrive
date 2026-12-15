import { Modal, Table, Typography } from 'antd'
import { useTranslation } from 'react-i18next'

const SHORTCUTS: { keys: string[]; action: string }[] = [
  { keys: ['Enter'], action: 'open' },
  { keys: ['F2'], action: 'rename' },
  { keys: ['Delete'], action: 'delete' },
  { keys: ['Ctrl', 'A'], action: 'selectAll' },
  { keys: ['Esc'], action: 'clear' },
  { keys: ['Ctrl', 'C'], action: 'copy' },
  { keys: ['Ctrl', 'X'], action: 'cut' },
  { keys: ['Ctrl', 'V'], action: 'paste' },
  { keys: ['Alt', '↑'], action: 'up' },
  { keys: ['?'], action: 'help' },
]

/** OneDrive's keyboard shortcut list (OD-022), opened with "?" in a folder. */
export default function ShortcutHelp({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  return (
    <Modal open={open} onCancel={onClose} footer={null} title={t('drive.shortcuts.title')} destroyOnHidden>
      <Table
        size="small"
        pagination={false}
        rowKey="action"
        dataSource={SHORTCUTS}
        columns={[
          {
            title: t('drive.shortcuts.keys'),
            key: 'keys',
            width: 150,
            render: (_, s) => (
              <span style={{ whiteSpace: 'nowrap' }}>
                {s.keys.map((k, i) => (
                  <span key={k}>
                    {i > 0 && ' + '}
                    <Typography.Text keyboard>{k}</Typography.Text>
                  </span>
                ))}
              </span>
            ),
          },
          { title: t('drive.shortcuts.action'), key: 'action', render: (_, s) => t(`drive.shortcuts.${s.action}`) },
        ]}
      />
    </Modal>
  )
}
