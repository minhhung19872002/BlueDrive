import { useState } from 'react'
import { App, Button, Checkbox, Empty, Flex, Form, Input, Modal, Popconfirm, Select, Switch, Tag, Typography } from 'antd'
import { DeleteOutlined, EditOutlined, PlusOutlined, ThunderboltOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  deleteLibraryRule,
  listLibraryRules,
  saveLibraryRule,
  type ColumnValue,
  type LibraryColumn,
  type LibraryRule,
  type LibraryRuleInput,
  type LibraryRuleTrigger,
} from '@/api/libraries'
import { useApiMutation } from '@/hooks/useApiMutation'
import PrincipalSelect from '@/features/sharing/PrincipalSelect'
import { ColumnValueInput } from './ColumnValueInput'
import { columnText } from './columnText'
import { splitPrincipal, type PrincipalValue } from '@/features/sharing/levels'

const TRIGGERS: LibraryRuleTrigger[] = ['file_added', 'file_changed', 'file_deleted', 'column_changed']

interface Props {
  workspaceId: string
  libraryId: string
  columns: LibraryColumn[]
  onClose: () => void
}

function RuleEditor({ rule, columns, onSave, onCancel, saving }: {
  rule: LibraryRule | null
  columns: LibraryColumn[]
  onSave: (input: LibraryRuleInput) => void
  onCancel: () => void
  saving: boolean
}) {
  const { t } = useTranslation()
  const [name, setName] = useState(rule?.name ?? '')
  const [trigger, setTrigger] = useState<LibraryRuleTrigger>(rule?.trigger ?? 'file_added')
  const [columnKey, setColumnKey] = useState<string | null>(rule?.columnKey ?? null)
  const [equalsText, setEqualsText] = useState(rule?.equalsText ?? '')
  const [people, setPeople] = useState<PrincipalValue[]>(rule?.people.map((p) => ({ value: `user:${p.id}`, label: p.name })) ?? [])
  const [email, setEmail] = useState(rule?.email ?? true)
  const [setKey, setSetKey] = useState<string | null>(rule?.setColumnKey ?? null)
  const [setValue, setSetValue] = useState<ColumnValue>(rule?.setValue ?? null)
  const column = columns.find((c) => c.key === columnKey)
  const canSet = trigger !== 'file_deleted'
  const watched = trigger === 'column_changed' ? columnKey : null
  const targets = columns.filter((c) => !c.unique && c.key !== watched)
  const target = canSet ? targets.find((c) => c.key === setKey) : undefined
  // A Yes/No switch that was never touched means "No".
  const targetValue = target?.type === 'boolean' ? setValue === true : setValue
  const valid = name.trim() && (people.length > 0 || !!target) && (trigger !== 'column_changed' || !!columnKey)
    && !(target?.required && (targetValue === null || targetValue === ''))

  return (
    <Form layout="vertical" className="bd-library-rule-editor">
      <Form.Item label={t('library.rules.name')} required>
        <Input value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
      </Form.Item>
      <Form.Item label={t('library.rules.when')}>
        <Select<LibraryRuleTrigger> value={trigger} onChange={setTrigger} options={TRIGGERS.map((x) => ({ value: x, label: t(`library.rules.trigger.${x}`) }))} />
      </Form.Item>
      {trigger === 'column_changed' && (
        <Flex gap={8} wrap>
          <Form.Item label={t('library.rules.column')} required style={{ flex: '1 1 180px' }}>
            <Select value={columnKey ?? undefined} onChange={setColumnKey} options={columns.map((c) => ({ value: c.key, label: c.name }))} />
          </Form.Item>
          <Form.Item label={t('library.rules.equals')} style={{ flex: '1 1 180px' }}>
            {column?.choices?.length ? (
              <Select allowClear value={equalsText || undefined} onChange={(v) => setEqualsText(v ?? '')} options={column.choices.map((c) => ({ value: c, label: c }))}
                placeholder={t('library.rules.anyValue')} />
            ) : (
              <Input value={equalsText} maxLength={500} onChange={(e) => setEqualsText(e.target.value)} placeholder={t('library.rules.anyValue')} />
            )}
          </Form.Item>
        </Flex>
      )}
      {canSet && targets.length > 0 && (
        <Flex gap={8} wrap>
          <Form.Item label={t('library.rules.setColumn')} style={{ flex: '1 1 180px' }}>
            <Select
              allowClear
              value={target?.key}
              placeholder={t('library.rules.setNothing')}
              onChange={(v) => {
                setSetKey(v ?? null)
                setSetValue(null)
              }}
              options={targets.map((c) => ({ value: c.key, label: c.name }))}
              aria-label={t('library.rules.setColumn')}
            />
          </Form.Item>
          {target && (
            <Form.Item label={t('library.rules.setTo')} required={target.required} extra={target.required || target.type === 'boolean' ? undefined : t('library.rules.setEmptyHint')} style={{ flex: '1 1 180px' }}>
              <ColumnValueInput column={target} value={targetValue} onChange={setSetValue} />
            </Form.Item>
          )}
        </Flex>
      )}
      <Form.Item label={t('library.rules.notify')} required={!target}>
        <PrincipalSelect multiple types={['user']} value={people} onChange={setPeople} />
      </Form.Item>
      <Checkbox checked={email} disabled={people.length === 0} onChange={(e) => setEmail(e.target.checked)}>
        {t('library.rules.email')}
      </Checkbox>
      <Flex justify="end" gap={8} style={{ marginTop: 16 }}>
        <Button onClick={onCancel}>{t('common.cancel')}</Button>
        <Button
          type="primary"
          disabled={!valid}
          loading={saving}
          onClick={() =>
            onSave({
              name: name.trim(),
              trigger,
              columnKey: trigger === 'column_changed' ? columnKey : null,
              equalsText: trigger === 'column_changed' && equalsText.trim() ? equalsText.trim() : null,
              userIds: people.map((p) => splitPrincipal(p.value).id),
              email,
              enabled: rule?.enabled ?? true,
              setColumnKey: target?.key ?? null,
              setValue: target ? targetValue : null,
            })
          }
        >
          {t('common.save')}
        </Button>
      </Flex>
    </Form>
  )
}

/** SharePoint's "Automate → Rules" of a library (SP-181), for who manages it. */
export default function LibraryRulesModal({ workspaceId, libraryId, columns, onClose }: Props) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const key = ['library-rules', libraryId]
  const rules = useQuery({ queryKey: key, queryFn: () => listLibraryRules(workspaceId, libraryId) })
  const [editing, setEditing] = useState<LibraryRule | 'new' | null>(null)
  const refresh = () => void qc.invalidateQueries({ queryKey: key })
  const save = useApiMutation((v: { input: LibraryRuleInput; id?: string }) => saveLibraryRule(workspaceId, libraryId, v.input, v.id), {
    successMessage: t('library.rules.saved'),
    onSuccess: () => {
      setEditing(null)
      refresh()
    },
  })
  const remove = useApiMutation((id: string) => deleteLibraryRule(workspaceId, libraryId, id), { onSuccess: refresh })
  const toggle = useApiMutation(
    (r: LibraryRule) =>
      saveLibraryRule(
        workspaceId,
        libraryId,
        { name: r.name, trigger: r.trigger, columnKey: r.columnKey, equalsText: r.equalsText, userIds: r.people.map((p) => p.id), email: r.email, enabled: !r.enabled,
          setColumnKey: r.setColumnKey, setValue: r.setValue },
        r.id,
      ),
    { onSuccess: (r) => { refresh(); void message.success(r.enabled ? t('library.rules.enabled') : t('library.rules.disabled')) } },
  )
  const describe = (r: LibraryRule) => {
    const col = columns.find((c) => c.key === r.columnKey)?.name ?? r.columnKey ?? ''
    const when = r.trigger === 'column_changed'
      ? r.equalsText ? t('library.rules.describeColumnValue', { column: col, value: r.equalsText }) : t('library.rules.describeColumn', { column: col })
      : t(`library.rules.trigger.${r.trigger}`)
    const target = columns.find((c) => c.key === r.setColumnKey)
    const actions = [
      // People and catalogue entries are stored by id: name the column only.
      r.setColumnKey && t(target && ['person', 'catalog'].includes(target.type) && r.setValue !== null ? 'library.rules.describeSetOnly' : 'library.rules.describeSet', {
        column: target?.name ?? r.setColumnKey,
        value: r.setValue === null ? t('library.noValue') : target ? columnText(target, r.setValue, t('common.yes'), t('common.no')) : String(r.setValue),
      }),
      r.people.length > 0 && t('library.rules.describeNotify', { people: r.people.map((p) => p.name).join(', ') }),
    ].filter(Boolean)
    return `${when} → ${actions.join('; ')}`
  }

  return (
    <Modal open title={t('library.rules.title')} onCancel={onClose} footer={null} width={620} destroyOnHidden>
      {editing ? (
        <RuleEditor
          rule={editing === 'new' ? null : editing}
          columns={columns}
          saving={save.isPending}
          onCancel={() => setEditing(null)}
          onSave={(input) => save.mutate({ input, id: editing === 'new' ? undefined : editing.id })}
        />
      ) : (
        <>
          <Typography.Paragraph type="secondary">{t('library.rules.hint')}</Typography.Paragraph>
          {(rules.data ?? []).length === 0 && !rules.isLoading ? (
            <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('library.rules.empty')} />
          ) : (
            <Flex vertical gap={8} style={{ marginBottom: 12 }}>
              {(rules.data ?? []).map((r) => (
                <Flex key={r.id} gap={8} align="center" className="bd-library-rule">
                  <ThunderboltOutlined style={{ flex: 'none' }} />
                  <Flex vertical style={{ flex: 1, minWidth: 0 }}>
                    <Typography.Text strong ellipsis>
                      {r.name} {r.email && r.people.length > 0 && <Tag>{t('library.rules.emailTag')}</Tag>}
                    </Typography.Text>
                    <Typography.Text type="secondary" ellipsis={{ tooltip: true }} style={{ fontSize: 12 }}>
                      {describe(r)}
                    </Typography.Text>
                  </Flex>
                  <Switch size="small" checked={r.enabled} loading={toggle.isPending && toggle.variables?.id === r.id} onChange={() => toggle.mutate(r)}
                    aria-label={t('library.rules.on')} />
                  <Button type="text" size="small" icon={<EditOutlined />} onClick={() => setEditing(r)} aria-label={t('common.edit')} />
                  <Popconfirm title={t('library.rules.deleteConfirm')} onConfirm={() => remove.mutate(r.id)}>
                    <Button type="text" size="small" danger icon={<DeleteOutlined />} aria-label={t('common.delete')} />
                  </Popconfirm>
                </Flex>
              ))}
            </Flex>
          )}
          <Button icon={<PlusOutlined />} onClick={() => setEditing('new')}>
            {t('library.rules.add')}
          </Button>
        </>
      )}
    </Modal>
  )
}
