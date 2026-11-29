import { useState } from 'react'
import { Button, Dropdown, Form, Modal, Select, Space, Table, Tag } from 'antd'
import { TeamOutlined, TranslationOutlined } from '@ant-design/icons'
import { useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import type { Page } from '@/api/pages'
import type { Site } from '@/api/sites'
import { createTranslation, setPageAudiences, updateTranslation } from '@/api/taxonomy'
import { useApiMutation } from '@/hooks/useApiMutation'
import ManagerPicker from '@/pages/admin/users/ManagerPicker'
import { AudiencePicker } from './webparts/panes'

type Translation = { pageId: string; language: string; status?: string | null; published: boolean; translatorId?: string | null; translatorName?: string | null }

/**
 * Multilingual pages (spec 6.2.8): switch to the page in another language, create translations (a copy to start from), assign translators,
 * track their status; and the page's audiences (spec 6.2.9, applied on the server in news and highlighted content).
 */
export default function PageTranslationsBar({ site, page }: { site: Site; page: Page & { translations?: Translation[]; audiences?: string[]; translationOfId?: string | null; translationStatus?: string | null } }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [audOpen, setAudOpen] = useState(false)
  const [language, setLanguage] = useState<string>()
  const [translator, setTranslator] = useState<string | null>(null)
  const [audiences, setAudiences] = useState<string[]>(page.audiences ?? [])
  const translations = page.translations ?? []
  const enabled = site.languages.translations ?? []
  const isSource = !page.translationOfId
  const refresh = () => void qc.invalidateQueries({ queryKey: ['pages'] })
  const create = useApiMutation(() => createTranslation(page.summary.id, language!, translator ?? undefined), {
    successMessage: t('taxonomy.translationCreated'),
    onSuccess: (id) => { setOpen(false); refresh(); navigate(`/sites/${site.alias}/pages/${id}?edit=1`) },
  })
  const status = useApiMutation((s: 'not_started' | 'in_progress' | 'done' | 'needs_update') => updateTranslation(page.summary.id, s, undefined), { onSuccess: refresh })
  const saveAud = useApiMutation(() => setPageAudiences(page.summary.id, audiences), { successMessage: t('taxonomy.saved'), onSuccess: () => { setAudOpen(false); refresh() } })
  const missing = enabled.filter((l) => l !== page.summary.language && !translations.some((x) => x.language === l))
  return (
    <Space wrap>
      {translations.length > 0 && (
        <Dropdown menu={{ items: translations.map((x) => ({ key: x.pageId, label: `${x.language.toUpperCase()}${x.published ? '' : ` (${t('pages.status.draft')})`}` })), onClick: ({ key }) => navigate(`/sites/${site.alias}/pages/${key}`) }}>
          <Button icon={<TranslationOutlined />}>{page.summary.language.toUpperCase()}</Button>
        </Dropdown>
      )}
      {page.translationStatus && page.rights.edit && (
        <Select size="small" style={{ width: 170 }} value={page.translationStatus} onChange={(v) => status.mutate(v as 'not_started' | 'in_progress' | 'done' | 'needs_update')} aria-label={t('taxonomy.translationStatus')}
          options={(['not_started', 'in_progress', 'done', 'needs_update'] as const).map((s) => ({ value: s, label: t(`taxonomy.translation.${s}`) }))} />
      )}
      {isSource && page.rights.edit && enabled.length > 0 && <Button icon={<TranslationOutlined />} onClick={() => setOpen(true)}>{t('taxonomy.translations')}</Button>}
      {page.rights.edit && <Button icon={<TeamOutlined />} onClick={() => setAudOpen(true)}>{t('taxonomy.audiences')}{(page.audiences?.length ?? 0) > 0 ? ` (${page.audiences!.length})` : ''}</Button>}
      <Modal open={open} width={640} title={t('taxonomy.translations')} onCancel={() => setOpen(false)} footer={null}>
        <Table size="small" rowKey="pageId" pagination={false} dataSource={translations} columns={[
          { title: t('taxonomy.language'), dataIndex: 'language', render: (v: string) => v.toUpperCase() },
          { title: t('taxonomy.translationStatus'), dataIndex: 'status', render: (v?: string) => (v ? <Tag>{t(`taxonomy.translation.${v}`)}</Tag> : null) },
          { title: t('taxonomy.translator'), dataIndex: 'translatorName' },
        ]} />
        {missing.length > 0 && (
          <Form layout="vertical" style={{ marginTop: 16 }}>
            <Form.Item label={t('taxonomy.language')}><Select value={language} onChange={setLanguage} options={missing.map((l) => ({ value: l, label: l.toUpperCase() }))} /></Form.Item>
            <Form.Item label={t('taxonomy.translator')}><ManagerPicker value={translator} onChange={setTranslator} /></Form.Item>
            <Button type="primary" disabled={!language} loading={create.isPending} onClick={() => create.mutate()}>{t('taxonomy.createTranslation')}</Button>
          </Form>
        )}
      </Modal>
      <Modal open={audOpen} title={t('taxonomy.audiences')} onCancel={() => setAudOpen(false)} onOk={() => saveAud.mutate()} confirmLoading={saveAud.isPending}>
        <p>{t('taxonomy.audiencesHint')}</p>
        <AudiencePicker value={audiences} onChange={setAudiences} />
      </Modal>
    </Space>
  )
}
