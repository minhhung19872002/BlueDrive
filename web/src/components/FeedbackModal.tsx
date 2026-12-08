import { App, Checkbox, Form, Input, Modal, Rate, Segmented, Select, Typography } from 'antd'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { FEEDBACK_AREAS, sendFeedback, type FeedbackArea, type FeedbackKind } from '@/api/feedback'

interface Values {
  kind: FeedbackKind
  rating: number
  area: FeedbackArea
  text: string
  contactAllowed: boolean
}

const MAX_TEXT = 4000

/** "Gửi góp ý": feedback about the product for the organisation's administrators (BlueAdmin contract 11.1). */
export default function FeedbackModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const [form] = Form.useForm<Values>()
  const send = useMutation({
    mutationFn: (v: Values) =>
      sendFeedback({ kind: v.kind, rating: v.rating || null, text: v.text.trim(), area: v.area, platform: 'web', appVersion: null, contactAllowed: !!v.contactAllowed }),
    onSuccess: () => {
      void message.success(t('feedback.sent'))
      form.resetFields()
      onClose()
    },
    onError: (e) => void message.error(getErrorMessage(e)),
  })
  return (
    <Modal
      open={open}
      title={t('feedback.title')}
      okText={t('feedback.send')}
      onOk={() => form.submit()}
      onCancel={onClose}
      confirmLoading={send.isPending}
      destroyOnHidden
    >
      <Form<Values> form={form} layout="vertical" initialValues={{ kind: 'suggestion', rating: 0, area: 'files', contactAllowed: false }}
        onFinish={(v) => send.mutate(v)}>
        <Form.Item name="kind" label={t('feedback.kind')}>
          <Segmented block options={(['praise', 'problem', 'suggestion'] as const).map((k) => ({ value: k, label: t(`feedback.kinds.${k}`) }))} />
        </Form.Item>
        <Form.Item name="rating" label={t('feedback.rating')}>
          <Rate aria-label={t('feedback.rating')} />
        </Form.Item>
        <Form.Item name="area" label={t('feedback.area')}>
          <Select aria-label={t('feedback.area')} options={FEEDBACK_AREAS.map((a) => ({ value: a, label: t(`feedback.areas.${a}`) }))} />
        </Form.Item>
        <Form.Item name="text" label={t('feedback.text')} rules={[{ required: true, whitespace: true, message: t('feedback.textRequired') }]}>
          <Input.TextArea rows={5} maxLength={MAX_TEXT} showCount placeholder={t('feedback.textPlaceholder')} aria-label={t('feedback.text')} />
        </Form.Item>
        <Form.Item name="contactAllowed" valuePropName="checked" extra={<Typography.Text type="secondary">{t('feedback.contactHint')}</Typography.Text>}>
          <Checkbox>{t('feedback.contact')}</Checkbox>
        </Form.Item>
      </Form>
    </Modal>
  )
}
