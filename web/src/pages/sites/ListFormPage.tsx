import { useState } from 'react'
import { Alert, Button, Card, Form, Result, Spin, Typography } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router-dom'
import { publicForm, submitPublicForm } from '@/api/lists'
import { useApiMutation } from '@/hooks/useApiMutation'
import FieldInput from '@/features/lists/FieldInput'
import { formSections } from '@/features/lists/listDisplay'

/** "Chia sẻ biểu mẫu" (spec 6.4.5): someone with the link adds an item without seeing the list. */
export default function ListFormPage() {
  const { t } = useTranslation()
  const { token = '' } = useParams()
  const form = useQuery({ queryKey: ['list-forms', token], queryFn: () => publicForm(token), retry: 0 })
  const [values, setValues] = useState<Record<string, unknown>>({})
  const [sent, setSent] = useState<number | null>(null)
  const submit = useApiMutation(() => submitPublicForm(token, values), { onSuccess: (n) => setSent(n) })
  if (form.isError) return <Result status="404" title={t('lists.share.notFound')} />
  if (!form.data) return <Spin />
  const f = form.data
  if (sent !== null)
    return (
      <Result status="success" title={t('lists.share.sent')} subTitle={t('lists.share.sentNumber', { number: sent })}
        extra={<Button onClick={() => { setValues({}); setSent(null) }}>{t('lists.share.another')}</Button>} />
    )
  const env = { listId: '', spaceId: '', people: {}, lookups: {} }
  return (
    <Card style={{ maxWidth: 720, margin: '24px auto' }} title={<><Typography.Text type="secondary">{f.siteTitle}</Typography.Text><Typography.Title level={3} style={{ margin: 0 }}>{f.listTitle}</Typography.Title></>}>
      {f.layout?.header && <Alert type="info" message={<span style={{ whiteSpace: 'pre-wrap' }}>{f.layout.header}</span>} style={{ marginBottom: 16 }} />}
      <Form layout="vertical" onFinish={() => submit.mutate()}>
        {formSections(f.layout, f.columns.filter((c) => c.type !== 'lookup' && c.type !== 'image'), '').map((s, i) => (
          <fieldset key={i} className="bs-form-section">
            {s.title && <legend>{s.title}</legend>}
            {s.columns.map((c) => (
              <Form.Item key={c.key} label={c.name} required={c.required} extra={c.description ?? undefined}>
                <FieldInput column={c} value={values[c.key]} onChange={(v) => setValues({ ...values, [c.key]: v })} env={env} />
              </Form.Item>
            ))}
          </fieldset>
        ))}
        {f.layout?.footer && <Typography.Paragraph type="secondary">{f.layout.footer}</Typography.Paragraph>}
        <Button type="primary" htmlType="submit" loading={submit.isPending}>{t('lists.share.submit')}</Button>
      </Form>
    </Card>
  )
}
