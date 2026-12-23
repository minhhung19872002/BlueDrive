import { useState } from 'react'
import { Alert, Button, Form, Input, Typography } from 'antd'
import { MailOutlined } from '@ant-design/icons'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getErrorMessage } from '@/api/errors'
import { sendLinkCode, verifyLinkCode } from '@/api/publicShare'
import type { PublicAccessGrant } from '@/types/sharing'

/** A link shared with an email address (OD-067): the visitor names the address and types the code sent to it. */
export default function CodeGate({ token, onOpen }: { token: string; onOpen: (grant: PublicAccessGrant) => void }) {
  const { t } = useTranslation()
  const [email, setEmail] = useState<string | null>(null)
  const send = useMutation({ mutationFn: (to: string) => sendLinkCode(token, to), onSuccess: (_, to) => setEmail(to) })
  const verify = useMutation({ mutationFn: (code: string) => verifyLinkCode(token, email!, code), onSuccess: onOpen })
  const error = verify.error ?? send.error
  return (
    <div className="bd-code-gate">
      <MailOutlined style={{ fontSize: 40, color: 'var(--bd-primary)' }} />
      <Typography.Title level={1} style={{ fontSize: 22, margin: '12px 0 4px' }}>
        {t('publicShare.code.title')}
      </Typography.Title>
      <Typography.Paragraph type="secondary" role="status" style={{ overflowWrap: 'anywhere' }}>
        {email ? t('publicShare.code.sent', { email }) : t('publicShare.code.hint')}
      </Typography.Paragraph>
      {error && <Alert type="error" showIcon title={getErrorMessage(error)} style={{ marginBottom: 16, textAlign: 'start' }} />}
      {email === null ? (
        <Form layout="vertical" onFinish={(v: { email: string }) => send.mutate(v.email.trim())}>
          <Form.Item name="email" label={t('publicShare.code.email')} rules={[{ required: true, type: 'email', transform: (v?: string) => v?.trim(), message: t('publicShare.code.emailInvalid') }]}>
            <Input type="email" autoComplete="email" autoFocus size="large" />
          </Form.Item>
          <Button type="primary" htmlType="submit" size="large" block loading={send.isPending}>
            {t('publicShare.code.send')}
          </Button>
        </Form>
      ) : (
        <Form layout="vertical" onFinish={(v: { code: string }) => verify.mutate(v.code.replace(/\s/g, ''))}>
          <Form.Item name="code" label={t('publicShare.code.code')} rules={[{ required: true, message: t('publicShare.code.codeInvalid') }, { pattern: /^\s*(\d\s*){8}$/, message: t('publicShare.code.codeInvalid') }]}>
            <Input inputMode="numeric" autoComplete="one-time-code" autoFocus size="large" maxLength={12} />
          </Form.Item>
          <Button type="primary" htmlType="submit" size="large" block loading={verify.isPending}>
            {t('publicShare.code.open')}
          </Button>
          <Button
            type="link"
            style={{ marginTop: 8 }}
            onClick={() => {
              setEmail(null)
              verify.reset()
            }}
          >
            {t('publicShare.code.again')}
          </Button>
        </Form>
      )}
    </div>
  )
}
