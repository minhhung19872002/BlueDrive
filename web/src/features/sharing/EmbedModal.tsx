import { useState } from 'react'
import { Button, Form, Input, Modal, Select } from 'antd'
import { CopyOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { copyText } from '@/utils/clipboard'

/** Width × height offered; 0 = as wide as the page allows. */
const SIZES = [
  [476, 288],
  [610, 367],
  [962, 565],
  [0, 480],
] as const

/** The code that shows a public link inside another site (OD-052). */
function embedCode(url: string, [width, height]: readonly [number, number]) {
  const at = url.lastIndexOf('/s/')
  const src = `${url.slice(0, at)}/embed/${url.slice(at + 3)}`
  return `<iframe src="${src}" width="${width || '100%'}" height="${height}" style="border:0" loading="lazy" allowfullscreen></iframe>`
}

export default function EmbedModal({ url, onClose }: { url: string; onClose: () => void }) {
  const { t } = useTranslation()
  const [size, setSize] = useState(1)
  const code = embedCode(url, SIZES[size])
  return (
    <Modal
      open
      title={t('sharing.embed.title')}
      onCancel={onClose}
      footer={[
        <Button key="close" onClick={onClose}>
          {t('common.close')}
        </Button>,
        <Button key="copy" type="primary" icon={<CopyOutlined />} onClick={() => void copyText(code)}>
          {t('sharing.embed.copy')}
        </Button>,
      ]}
    >
      <p>{t('sharing.embed.hint')}</p>
      <Form layout="vertical">
        <Form.Item label={t('sharing.embed.size')} htmlFor="embed-size">
          <Select
            id="embed-size"
            value={size}
            onChange={setSize}
            options={SIZES.map(([w, h], i) => ({ value: i, label: w ? `${w} × ${h}` : t('sharing.embed.fullWidth', { height: h }) }))}
          />
        </Form.Item>
        <Form.Item label={t('sharing.embed.code')} htmlFor="embed-code" style={{ marginBottom: 0 }}>
          <Input.TextArea id="embed-code" readOnly value={code} autoSize onFocus={(e) => e.target.select()} style={{ fontFamily: 'monospace' }} />
        </Form.Item>
      </Form>
    </Modal>
  )
}
