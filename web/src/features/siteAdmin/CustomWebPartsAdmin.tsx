import { App, Button, Popconfirm, Space, Table, Tag, Typography, Upload } from 'antd'
import { UploadOutlined } from '@ant-design/icons'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import dayjs from 'dayjs'
import { decideCustomWebPart, listCustomWebParts, submitCustomWebPart, type CustomWebPartManifest, type CustomWebPartStatus } from '@/api/webparts'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatBytes } from '@/utils/format'

const COLORS: Record<CustomWebPartStatus, string> = { pending: 'blue', approved: 'green', rejected: 'red', disabled: 'default' }

/** Custom web part packages (Phase 10): upload a package (.json: manifest + html), approve, reject or disable. */
export default function CustomWebPartsAdmin() {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const parts = useQuery({ queryKey: ['custom-webparts', 'all'], queryFn: () => listCustomWebParts(true) })
  const refresh = () => {
    void qc.invalidateQueries({ queryKey: ['custom-webparts'] })
  }
  const decide = useApiMutation((v: { id: string; status: CustomWebPartStatus }) => decideCustomWebPart(v.id, v.status), {
    successMessage: t('siteAdmin.saved'),
    onSuccess: refresh,
  })
  const submit = useApiMutation((v: { manifest: CustomWebPartManifest; html: string }) => submitCustomWebPart(v.manifest, v.html), {
    successMessage: t('siteAdmin.webparts.submitted'),
    onSuccess: refresh,
  })
  return (
    <>
      <Space style={{ marginBottom: 12 }} wrap>
        <Upload
          accept=".json,application/json"
          showUploadList={false}
          beforeUpload={async (file) => {
            try {
              const pkg = JSON.parse(await file.text()) as { manifest?: CustomWebPartManifest; html?: string }
              if (!pkg.manifest || typeof pkg.html !== 'string') throw new Error('shape')
              submit.mutate({ manifest: pkg.manifest, html: pkg.html })
            } catch {
              message.error(t('siteAdmin.webparts.badPackage'))
            }
            return false
          }}
        >
          <Button icon={<UploadOutlined />} loading={submit.isPending}>{t('siteAdmin.webparts.upload')}</Button>
        </Upload>
        <Typography.Text type="secondary">{t('siteAdmin.webparts.hint')}</Typography.Text>
      </Space>
      <Table
        rowKey="id"
        size="small"
        loading={parts.isLoading}
        dataSource={parts.data ?? []}
        pagination={{ pageSize: 50 }}
        columns={[
          { title: t('siteAdmin.webparts.name'), render: (_, p) => <><strong>{p.name}</strong> <Typography.Text type="secondary">{p.key}</Typography.Text></> },
          { title: t('siteAdmin.webparts.version'), dataIndex: 'version' },
          { title: t('siteAdmin.webparts.scopes'), render: (_, p) => (p.scopes.length ? p.scopes.map((s) => <Tag key={s}>{s}</Tag>) : <Typography.Text type="secondary">—</Typography.Text>) },
          { title: t('siteAdmin.webparts.size'), render: (_, p) => formatBytes(p.sizeBytes) },
          { title: t('siteAdmin.webparts.submittedBy'), render: (_, p) => `${p.submittedBy ?? ''} · ${dayjs(p.createdAt).format('L')}` },
          { title: t('siteAdmin.state'), render: (_, p) => <Tag color={COLORS[p.status]}>{t(`siteAdmin.webparts.statuses.${p.status}`)}</Tag> },
          {
            title: '',
            render: (_, p) => (
              <Space>
                {p.status !== 'approved' && p.status !== 'disabled' && (
                  <Popconfirm title={t('siteAdmin.webparts.approveConfirm', { scopes: p.scopes.join(', ') || '—' })} onConfirm={() => decide.mutate({ id: p.id, status: 'approved' })}>
                    <Button size="small" type="primary">{t('siteAdmin.webparts.approve')}</Button>
                  </Popconfirm>
                )}
                {p.status === 'pending' && <Button size="small" danger onClick={() => decide.mutate({ id: p.id, status: 'rejected' })}>{t('siteAdmin.webparts.reject')}</Button>}
                {p.status === 'approved' && <Button size="small" danger onClick={() => decide.mutate({ id: p.id, status: 'disabled' })}>{t('siteAdmin.webparts.disable')}</Button>}
              </Space>
            ),
          },
        ]}
      />
    </>
  )
}
