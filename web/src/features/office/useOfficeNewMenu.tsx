import { useCallback, useMemo, type ReactNode } from 'react'
import type { MenuProps } from 'antd'
import { FileExcelOutlined, FilePptOutlined, FileTextOutlined, FileWordOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { listBlueOfficeExtensions } from '@/api/office'
import { editorUrl, isOfficeEditable } from './officeFiles'
import type { NewMenuExtension } from '@/features/drive/explorer/types'
import { useAuthStore } from '@/stores/auth'
import { useDriveUi } from '@/stores/driveUi'
import { useOfficeNew } from '@/stores/officeNew'
import type { DriveTarget } from '@/types/drive'
import type { OfficeKind } from '@/types/collab'
import { getMessage } from '@/utils/antdStatic'

const KINDS: { kind: OfficeKind; icon: ReactNode }[] = [
  { kind: 'docx', icon: <FileWordOutlined style={{ color: '#2b579a' }} /> },
  { kind: 'xlsx', icon: <FileExcelOutlined style={{ color: '#217346' }} /> },
  { kind: 'pptx', icon: <FilePptOutlined style={{ color: '#d24726' }} /> },
  { kind: 'txt', icon: <FileTextOutlined /> },
]

const KEY_PREFIX = 'office:'

/** Kinds BlueOffice creates (WOPI editnew): "New" makes them there, under BlueOffice's names. Empty when BlueOffice is off. */
export function useBlueOfficeCreates(enabled = true): ReadonlySet<string> {
  const q = useQuery({ queryKey: ['blueoffice', 'extensions'], queryFn: listBlueOfficeExtensions, staleTime: 60 * 60 * 1000, enabled })
  return useMemo(() => new Set(q.data?.create ?? []), [q.data])
}

/** Address of the editor that opens a file: BlueOffice where the organisation chose it and it does what is asked with the type, else the built-in one. */
export function useEditorUrl(): (file: { id: string; extension?: string | null; watermark?: boolean }, forceView?: boolean) => string {
  const q = useQuery({ queryKey: ['blueoffice', 'extensions'], queryFn: listBlueOfficeExtensions, staleTime: 60 * 60 * 1000 })
  return useCallback(
    (file, forceView = false) => {
      const ext = (file.extension ?? '').toLowerCase().replace(/^\./, '')
      // BlueOffice does not open watermarked files. A type it only shows (OpenDocument) is still edited in the built-in editor.
      const suits = q.data?.open.includes(ext) && (forceView || !isOfficeEditable(ext) || q.data.edit.includes(ext))
      if (q.data?.preferred && suits && !file.watermark) return `/files/${file.id}/office${forceView ? '?action=view' : ''}`
      return editorUrl(file.id, forceView)
    },
    [q.data],
  )
}

/** Menu label of a kind: BlueOffice's name when it creates the kind, else the built-in editor's. */
export function newDocLabel(t: (key: string) => string, kind: OfficeKind, blueOffice: ReadonlySet<string>): string {
  return blueOffice.has(kind) ? t(`blueOffice.menu_${kind}`) : t(`collab.newDoc.menu.${kind}`)
}

/** Name shown in the dialog title: the explorer's folder when it is the target, else a generic label. */
function targetName(target: DriveTarget, fallback: string): string {
  const ex = useDriveUi.getState().explorer
  return ex && ex.workspaceId === target.workspaceId && ex.folderId === target.folderId ? ex.name : fallback
}

/** "Mới" entries of FileExplorer (extraNewMenuItems): Word / Excel / PowerPoint / .txt from blank templates. */
export function useOfficeNewExtensions(): NewMenuExtension[] {
  const { t } = useTranslation()
  const blueOffice = useBlueOfficeCreates()
  return useMemo(
    () =>
      KINDS.map(({ kind, icon }) => ({
        key: `${KEY_PREFIX}${kind}`,
        icon,
        label: newDocLabel(t, kind, blueOffice),
        onClick: (target: DriveTarget) =>
          useOfficeNew.getState().open({ kind, target, targetName: targetName(target, t('collab.newDoc.thisFolder')) }),
      })),
    [t, blueOffice],
  )
}

/**
 * Same entries for the header "Mới" menu: target = folder shown by the current explorer (when uploads are
 * allowed there), otherwise the personal root ("Tài liệu của tôi").
 */
export function useOfficeHeaderMenu() {
  const { t } = useTranslation()
  const blueOffice = useBlueOfficeCreates()
  const items = useMemo<NonNullable<MenuProps['items']>>(
    () => KINDS.map(({ kind, icon }) => ({ key: `${KEY_PREFIX}${kind}`, icon, label: newDocLabel(t, kind, blueOffice) })),
    [t, blueOffice],
  )

  /** Handle a header menu key; returns false when the key is not an office entry. */
  const handle = useCallback(
    (key: string): boolean => {
      if (!key.startsWith(KEY_PREFIX)) return false
      const kind = key.slice(KEY_PREFIX.length) as OfficeKind
      const explorer = useDriveUi.getState().explorer
      if (explorer) {
        if (!explorer.canUpload) {
          void getMessage().warning(t('upload.noPermissionHere'))
          return true
        }
        useOfficeNew.getState().open({
          kind,
          target: { workspaceId: explorer.workspaceId, folderId: explorer.folderId },
          targetName: explorer.name,
        })
        return true
      }
      const personal = useAuthStore.getState().user?.personalWorkspaceId
      if (!personal) {
        void getMessage().error(t('upload.noPersonalWorkspace'))
        return true
      }
      useOfficeNew.getState().open({ kind, target: { workspaceId: personal, folderId: null }, targetName: t('menu.myDrive') })
      return true
    },
    [t],
  )

  return { items, handle }
}
