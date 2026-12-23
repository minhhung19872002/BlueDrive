import { useEffect, useRef, useState } from 'react'
import dayjs from 'dayjs'
import { Alert, Button, Result, Typography } from 'antd'
import { LockOutlined, SafetyCertificateOutlined, UnlockOutlined } from '@ant-design/icons'
import { useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import { getErrorMessage } from '@/api/errors'
import { qk } from '@/api/queryKeys'
import { lockVault, needsVaultSignIn, openVault, signInForVault, type Vault } from '@/api/vault'
import PageHeader from '@/components/PageHeader'
import PageLoading from '@/components/PageLoading'
import FileExplorer from '@/features/drive/explorer/FileExplorer'
import { useFolderSearchParam } from '@/features/drive/useFolderSearchParam'
import { useVault } from '@/features/drive/vault/useVault'
import { useOfficeNewExtensions } from '@/features/office/useOfficeNewMenu'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useAuthStore } from '@/stores/auth'

/** OD-013 Personal Vault: locked until the person signs in again with two steps, then a drive like My files. */
export default function VaultPage() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const personal = useAuthStore((s) => s.user?.personalWorkspaceId)
  const vault = useVault()
  const [params, setParams] = useSearchParams()
  const [folderId, setFolderId] = useFolderSearchParam()
  const officeItems = useOfficeNewExtensions()
  const back = params.get('open') === '1'
  const [notConfirmed, setNotConfirmed] = useState(false)
  const store = (v: Vault) => queryClient.setQueryData(qk.vault, v)

  const open = useApiMutation<Vault, { back: boolean }>(() => openVault(), {
    onSuccess: store,
    onError: (e, asked) => {
      if (!needsVaultSignIn(e)) return false
      // Back from BlueID and still refused: the sign-in had only one step. Asking again by itself would go round in circles.
      if (asked.back) setNotConfirmed(true)
      else signInForVault()
      return true
    },
  })
  const lock = useApiMutation(() => lockVault(), { onSuccess: store, successMessage: t('vault.locked') })

  // Back from the sign-in: open it at once, and only once.
  const asked = useRef(false)
  const { mutate } = open
  useEffect(() => {
    if (!back || asked.current) return
    asked.current = true
    setParams({}, { replace: true })
    mutate({ back: true })
  }, [back, mutate, setParams])

  if (!personal) return <Result status="info" title={t('vault.title')} subTitle={t('vault.noDrive')} />
  if (vault.isError) return <Result status="warning" title={t('vault.title')} subTitle={getErrorMessage(vault.error)} />
  if (!vault.data || back) return <PageLoading />

  const { workspaceId, expiresAt } = vault.data
  if (vault.data.open && workspaceId)
    return (
      <FileExplorer
        workspaceId={workspaceId}
        folderId={folderId}
        onFolderChange={setFolderId}
        header={
          <PageHeader
            title={t('vault.title')}
            description={expiresAt ? t('vault.locksAt', { time: dayjs(expiresAt).format('HH:mm') }) : undefined}
            extra={
              <Button icon={<LockOutlined />} loading={lock.isPending} onClick={() => lock.mutate()}>
                {t('vault.lock')}
              </Button>
            }
          />
        }
        extraNewMenuItems={officeItems}
      />
    )

  const isNew = !workspaceId
  return (
    <section className="bd-vault-locked">
      <SafetyCertificateOutlined className="bd-vault-locked-icon" aria-hidden />
      <Typography.Title level={3} style={{ margin: 0 }}>
        {isNew ? t('vault.title') : t('vault.isLocked')}
      </Typography.Title>
      <Typography.Paragraph type="secondary" style={{ margin: 0 }}>
        {isNew ? t('vault.intro') : t('vault.unlockHint')}
      </Typography.Paragraph>
      {isNew && (
        <ul className="bd-vault-points">
          <li>{t('vault.pointTwoSteps')}</li>
          <li>{t('vault.pointLocks')}</li>
          <li>{t('vault.pointPrivate')}</li>
          <li>{t('vault.pointBrowser')}</li>
        </ul>
      )}
      {notConfirmed && <Alert type="warning" showIcon title={t('vault.notConfirmed')} style={{ textAlign: 'start' }} />}
      <Button
        type="primary"
        size="large"
        icon={<UnlockOutlined />}
        loading={open.isPending}
        onClick={() => {
          // After a sign-in that was not enough, go straight to a new one.
          if (notConfirmed) signInForVault()
          else open.mutate({ back: false })
        }}
      >
        {isNew ? t('vault.setUp') : t('vault.unlock')}
      </Button>
    </section>
  )
}
