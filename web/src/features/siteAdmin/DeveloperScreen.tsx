import { Alert, Card, Space, Table, Tag, Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import { BLUEID_APP_ROLES } from '@/api/webparts'
import PageHeader from '@/components/PageHeader'

/** How programs reach the BlueSite public API: applications of the tenant registered in BlueID (step B6; personal tokens removed in B9b-3). */
export default function DeveloperScreen() {
  const { t } = useTranslation()
  const endpoint = `${window.location.origin}/api/v1/public`
  return (
    <>
      <PageHeader title={t('siteAdmin.developer.title')} description={t('siteAdmin.developer.description')} />
      <Space direction="vertical" style={{ width: '100%' }} size="large">
        <Card title={t('siteAdmin.developer.steps')}>
          <ol style={{ paddingInlineStart: 20, margin: 0 }}>
            <li>{t('siteAdmin.developer.step1')}</li>
            <li>{t('siteAdmin.developer.step2')}</li>
            <li>{t('siteAdmin.developer.step3')}</li>
          </ol>
          <Typography.Paragraph style={{ marginTop: 16, marginBottom: 0 }}>
            {t('siteAdmin.developer.endpoint')}: <Typography.Text code copyable>{endpoint}</Typography.Text>
          </Typography.Paragraph>
        </Card>
        <Card title={t('siteAdmin.developer.roles')}>
          <Table
            rowKey="role"
            size="small"
            pagination={false}
            dataSource={BLUEID_APP_ROLES}
            columns={[
              { title: t('siteAdmin.developer.role'), render: (_, r) => <Typography.Text code>{r.role}</Typography.Text> },
              {
                title: t('siteAdmin.developer.scopes'),
                render: (_, r) => r.scopes.map((s) => <Tag key={s} title={t(`siteAdmin.developer.scopeNames.${s.replace('.', '_')}`)}>{s}</Tag>),
              },
            ]}
          />
          <Typography.Paragraph type="secondary" style={{ marginTop: 12, marginBottom: 0 }}>
            {t('siteAdmin.developer.reach')}
          </Typography.Paragraph>
        </Card>
        <Alert type="info" showIcon message={t('siteAdmin.developer.personalGone')} />
      </Space>
    </>
  )
}
