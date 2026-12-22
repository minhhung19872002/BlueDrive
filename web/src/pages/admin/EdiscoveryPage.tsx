import { useState } from 'react'
import { Button, Form, Input, Modal, Table, Tag, Typography } from 'antd'
import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { createCase, listCases, type CaseListItem, type SaveCase } from '@/api/ediscovery'
import PageHeader from '@/components/PageHeader'
import { useApiMutation } from '@/hooks/useApiMutation'
import { formatDateTime } from '@/utils/format'

/** The eDiscovery cases of the organisation (OD-182). */
export default function EdiscoveryPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [form] = Form.useForm<SaveCase>()
  const [creating, setCreating] = useState(false)
  const list = useQuery({ queryKey: ['ediscovery'], queryFn: listCases })
  const create = useApiMutation(createCase, {
    invalidate: [['ediscovery']],
    onSuccess: ({ id }) => navigate(`/admin/ediscovery/${id}`),
  })
  return (
    <>
      <PageHeader
        title={t('menu.ediscovery')}
        description={t('ediscovery.description')}
        extra={
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('ediscovery.newCase')}
          </Button>
        }
      />
      <Table<CaseListItem>
        rowKey="id"
        loading={list.isLoading}
        dataSource={list.data ?? []}
        pagination={false}
        scroll={{ x: 'max-content' }}
        locale={{ emptyText: t('ediscovery.empty') }}
        columns={[
          {
            title: t('ediscovery.name'),
            key: 'name',
            render: (_, c) => (
              <div style={{ maxWidth: 420 }}>
                <Link to={`/admin/ediscovery/${c.id}`}>{c.name}</Link>
                {c.description && (
                  <Typography.Paragraph type="secondary" ellipsis style={{ margin: 0 }}>
                    {c.description}
                  </Typography.Paragraph>
                )}
              </div>
            ),
          },
          {
            title: t('common.status'),
            key: 'status',
            render: (_, c) => (c.closedAt ? <Tag>{t('ediscovery.closed')}</Tag> : <Tag color="blue">{t('ediscovery.open')}</Tag>),
          },
          { title: t('ediscovery.holds'), dataIndex: 'activeHolds' },
          { title: t('ediscovery.created'), key: 'created', render: (_, c) => `${c.createdByName ?? '—'} · ${formatDateTime(c.createdAt)}` },
        ]}
      />
      {creating && (
        <Modal
          open
          title={t('ediscovery.newCase')}
          okText={t('ediscovery.create')}
          okButtonProps={{ loading: create.isPending }}
          onOk={() => form.submit()}
          onCancel={() => setCreating(false)}
          destroyOnHidden
        >
          <Form form={form} layout="vertical" onFinish={(v) => create.mutate(v)}>
            <Form.Item name="name" label={t('ediscovery.name')} rules={[{ required: true, whitespace: true }]}>
              <Input maxLength={200} />
            </Form.Item>
            <Form.Item name="description" label={t('ediscovery.about')}>
              <Input.TextArea rows={3} maxLength={2000} />
            </Form.Item>
          </Form>
        </Modal>
      )}
    </>
  )
}
