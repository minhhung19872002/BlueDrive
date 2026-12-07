import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { createDocument, listBlueOfficeExtensions } from '@/api/office'
import { qk } from '@/api/queryKeys'
import NameModal from '@/features/drive/dialogs/NameModal'
import { useApiMutation } from '@/hooks/useApiMutation'
import { useOfficeNew } from '@/stores/officeNew'
import { editorUrl } from './officeFiles'

/** Global "Mới → Tài liệu Word / Bảng tính / Trình chiếu / Văn bản" dialog (#21, #33): asks the name, creates, opens the editor. */
export default function OfficeNewHost() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const request = useOfficeNew((s) => s.request)
  const close = useOfficeNew((s) => s.close)
  // BlueOffice creates this type (WOPI editnew): an empty file opened there; otherwise a blank template in the built-in editor.
  const blueOffice = useQuery({ queryKey: ['blueoffice', 'extensions'], queryFn: listBlueOfficeExtensions, staleTime: 60 * 60 * 1000, enabled: !!request })
  const inBlueOffice = !!request && (blueOffice.data?.create ?? []).includes(request.kind)
  const create = useApiMutation(
    (name: string) =>
      createDocument({
        workspaceId: request!.target.workspaceId,
        folderId: request!.target.folderId,
        kind: request!.kind,
        name: name || null,
        empty: inBlueOffice,
      }),
    {
      successMessage: (r) => t('collab.newDoc.created', { name: r.name }),
      invalidate: [qk.drive, qk.workspaces],
      onSuccess: (r) => {
        close()
        navigate(inBlueOffice ? `/files/${r.fileId}/office` : editorUrl(r.fileId))
      },
    },
  )
  if (!request) return null
  return (
    <NameModal
      key={`${request.kind}:${request.target.workspaceId}:${request.target.folderId ?? 'root'}`}
      title={t(`collab.newDoc.title.${request.kind}`, { name: request.targetName })}
      label={t('collab.newDoc.nameLabel', { ext: request.kind })}
      initialName={t(`collab.newDoc.defaultName.${request.kind}`)}
      okText={t('collab.newDoc.createAndOpen')}
      loading={create.isPending || blueOffice.isLoading}
      onSubmit={(name) => create.mutateAsync(name.replace(new RegExp(`\\.${request.kind}$`, 'i'), ''))}
      onClose={close}
    />
  )
}
