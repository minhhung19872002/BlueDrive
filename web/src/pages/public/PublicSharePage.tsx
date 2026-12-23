import { useEffect, useState } from 'react'
import { Button, Result, Spin, Typography } from 'antd'
import { DownloadOutlined, ExportOutlined, LoginOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router-dom'
import { errorStatus } from '@/api/formErrors'
import { getErrorMessage } from '@/api/errors'
import { bffSignIn } from '@/api/identity'
import { getPublicShare, openPublicShare, publicContentUrl } from '@/api/publicShare'
import FileTypeIcon from '@/features/drive/components/FileTypeIcon'
import { previewKind } from '@/features/drive/utils'
import MediaPreview from '@/features/drive/viewer/MediaPreview'
import { needsOfficeViewer } from '@/features/office/officeFiles'
import PublicOfficeViewer from '@/features/office/PublicOfficeViewer'
import { useBranding } from '@/hooks/useLookups'
import type { PublicAccessGrant, PublicShareInfo } from '@/types/sharing'
import { formatBytes, formatDateTime } from '@/utils/format'
import CodeGate from './CodeGate'
import PublicFolderView from './PublicFolderView'

/** The grant of a link opened with a code, kept for this tab so that a reload doesn't ask for another one. */
function keptGrant(token: string): PublicAccessGrant | null {
  try {
    const g = JSON.parse(sessionStorage.getItem(`bd.link.${token}`) ?? 'null') as PublicAccessGrant | null
    return g && new Date(g.expiresAt).getTime() > Date.now() ? g : null
  } catch {
    return null
  }
}

function keepGrant(token: string, grant: PublicAccessGrant) {
  try {
    sessionStorage.setItem(`bd.link.${token}`, JSON.stringify(grant))
  } catch {
    // Without storage a reload asks for a new code.
  }
}

function ShareError({ error }: { error: unknown }) {
  const { t } = useTranslation()
  const status = errorStatus(error)
  return (
    <Result
      status={status === 404 ? '404' : 'warning'}
      title={
        status === 410 ? t('publicShare.goneTitle')
          : status === 404 ? t('publicShare.notFoundTitle')
          : status === 403 ? t('publicShare.noAccessTitle')
          : t('publicShare.errorTitle')
      }
      subTitle={getErrorMessage(error, { 404: t('publicShare.notFound') })}
    />
  )
}

function FileView({ token, access, info, allowDownload }: { token: string; access: string; info: PublicShareInfo; allowDownload: boolean }) {
  const { t } = useTranslation()
  const kind = previewKind(info.mimeType, info.mediaType, info.extension)
  const download = allowDownload ? (
    <Button type="primary" icon={<DownloadOutlined />} href={publicContentUrl(token, access, null, true)}>
      {t('actions.download')}
    </Button>
  ) : null
  if (needsOfficeViewer(info.extension))
    return (
      <div className="bd-public-stage">
        <PublicOfficeViewer token={token} access={access} extra={download} />
      </div>
    )
  return (
    <div className="bd-public-stage">
      <MediaPreview
        kind={kind}
        src={publicContentUrl(token, access)}
        name={info.name}
        sizeBytes={info.sizeBytes}
        fallback={
          <Result
            icon={<FileTypeIcon type="file" mediaType={info.mediaType} extension={info.extension} size={96} />}
            title={info.name}
            subTitle={
              allowDownload ? t('viewer.noPreview', { size: formatBytes(info.sizeBytes) }) : t('publicShare.noPreviewNoDownload')
            }
            extra={download}
          />
        }
      />
    </div>
  )
}

/**
 * Public page /s/:token (#49): login / access gate for restricted links, then file preview or folder browsing.
 * `embedded`: the same inside a page of another site (/embed/:token, OD-052) — a slim bar, and BlueDrive opens in a tab of its own.
 */
export default function PublicSharePage({ embedded = false }: { embedded?: boolean }) {
  const { token = '' } = useParams<{ token: string }>()
  const { t } = useTranslation()
  const branding = useBranding()

  const [kept] = useState(() => keptGrant(token))
  const [proved, setProved] = useState<PublicAccessGrant | null>(null)
  const info = useQuery({ queryKey: ['public-share', token], queryFn: () => getPublicShare(token, kept?.accessToken), retry: 0 })
  const open = useMutation({ mutationFn: () => openPublicShare(token) })
  const data = info.data
  const autoOpen = !!data && !data.needsCode && !kept

  useEffect(() => {
    if (autoOpen && open.isIdle) open.mutate()
  }, [autoOpen, open])

  const grant = proved ?? (data && !data.needsCode && kept ? kept : open.data)
  const access = grant?.accessToken
  const canDownload = !!grant?.allowDownload
  // The link requires sign-in and there is no BlueDrive session (or it ended): offer the BlueID sign-in, back here afterwards.
  const needsLogin = open.isError && errorStatus(open.error) === 401

  let body
  if (info.isLoading) body = <Spin size="large" />
  else if (info.isError) body = <ShareError error={info.error} />
  else if (data?.needsCode && !proved)
    body = (
      <CodeGate
        token={token}
        onOpen={(g) => {
          keepGrant(token, g)
          setProved(g)
        }}
      />
    )
  else if (data && needsLogin)
    body = (
      <Result
        icon={<LoginOutlined />}
        title={t('publicShare.loginTitle')}
        subTitle={t('publicShare.loginHint')}
        extra={
          embedded ? (
            <Button type="primary" href={`/s/${token}`} target="_blank">
              {t('publicShare.openInBlueDrive')}
            </Button>
          ) : (
            <Button type="primary" icon={<LoginOutlined />} onClick={() => bffSignIn()}>
              {t('auth.login')}
            </Button>
          )
        }
      />
    )
  else if (data && !access && open.isError) body = <ShareError error={open.error} />
  else if (data && access)
    body =
      data.resourceType === 'folder' ? (
        <PublicFolderView token={token} access={access} allowDownload={canDownload} rootName={data.name} />
      ) : (
        <FileView token={token} access={access} info={data} allowDownload={canDownload} />
      )
  else body = <Spin size="large" />

  if (embedded)
    return (
      <div className="bd-public bd-embed">
        <main className="bd-public-main">{body}</main>
        {data && (
          <footer className="bd-embed-bar">
            <Typography.Text ellipsis title={data.name}>
              <FileTypeIcon type={data.resourceType === 'folder' ? 'folder' : 'file'} mediaType={data.mediaType} extension={data.extension} size={16} /> {data.name}
            </Typography.Text>
            <Button size="small" type="link" href={`/s/${token}`} target="_blank" icon={<ExportOutlined />}>
              {t('publicShare.openInBlueDrive')}
            </Button>
          </footer>
        )}
      </div>
    )

  return (
    <div className="bd-public">
      <header className="bd-public-header">
        <Link to="/" className="bd-logo">
          <img src={branding.data?.logoUrl || '/logo.svg'} alt="" width={28} height={28} style={{ objectFit: 'contain' }} />
          <span className="bd-logo-text">{branding.data?.appName || t('common.appName')}</span>
        </Link>
        {data && (
          <div className="bd-public-meta">
            <Typography.Text strong ellipsis style={{ maxWidth: '100%' }}>
              <FileTypeIcon type={data.resourceType === 'folder' ? 'folder' : 'file'} mediaType={data.mediaType} extension={data.extension} size={16} />{' '}
              {data.name}
            </Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('publicShare.sharedBy', { name: data.sharedByName })}
              {data.organizationName && ` · ${data.organizationName}`}
              {' · '}
              {data.expiresAt ? t('sharing.expiresOn', { date: formatDateTime(data.expiresAt) }) : t('sharing.noExpiry')}
            </Typography.Text>
          </div>
        )}
        {data && access && data.resourceType === 'file' && canDownload && (
          <Button type="primary" icon={<DownloadOutlined />} href={publicContentUrl(token, access, null, true)}>
            {t('actions.download')}
          </Button>
        )}
      </header>
      <main className="bd-public-main">{body}</main>
    </div>
  )
}
