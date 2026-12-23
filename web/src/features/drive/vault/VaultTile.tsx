import { LockOutlined, SafetyCertificateOutlined, UnlockOutlined } from '@ant-design/icons'
import { Typography } from 'antd'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { useVault } from './useVault'

/** The way into the Personal Vault at the top of My files, with its state. */
export default function VaultTile() {
  const { t } = useTranslation()
  const { data } = useVault()
  if (!data) return null
  const state = data.open ? t('vault.stateOpen') : data.workspaceId ? t('vault.stateLocked') : t('vault.stateNew')
  return (
    <Link to="/vault" className="bd-vault-tile">
      <SafetyCertificateOutlined className="bd-vault-tile-icon" aria-hidden />
      <span className="bd-vault-tile-text">
        <Typography.Text strong ellipsis>
          {t('vault.title')}
        </Typography.Text>
        <Typography.Text type="secondary" ellipsis style={{ fontSize: 12 }}>
          {data.open ? <UnlockOutlined aria-hidden /> : <LockOutlined aria-hidden />} {state}
        </Typography.Text>
      </span>
    </Link>
  )
}
