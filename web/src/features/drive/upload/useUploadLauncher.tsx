import { useCallback } from 'react'
import { App, Button } from 'antd'
import { useTranslation } from 'react-i18next'
import { getUploadConflicts, type UploadConflict } from '@/api/drive'
import { showApiError } from '@/api/errors'
import { useAuthStore } from '@/stores/auth'
import { useDriveUi } from '@/stores/driveUi'
import { useUploadStore } from '@/stores/uploads'
import type { DriveTarget } from '@/types/drive'
import { getMessage } from '@/utils/antdStatic'
import { pickFiles, type PickedFile } from './filePicker'

export interface NamedTarget extends DriveTarget {
  name: string
}

/**
 * Upload / create-folder entry points used by the header and the explorer.
 * Without an explicit target they use the folder shown by the current explorer, else the personal root.
 */
export function useUploadLauncher() {
  const { t } = useTranslation()
  const { modal } = App.useApp()

  /** OneDrive's "file already exists": one choice for all the taken names (Replace / Keep both / Skip); null = the dialog was closed. */
  const askConflicts = useCallback(
    (conflicts: UploadConflict[], folder: string) =>
      new Promise<'replace' | 'keep' | 'skip' | null>((resolve) => {
        const fixed = conflicts.filter((c) => !c.canReplace).map((c) => c.name)
        const list = (names: string[]) => names.slice(0, 3).map((n) => `“${n}”`).join(', ') + (names.length > 3 ? ` (+${names.length - 3})` : '')
        let done = false
        const finish = (choice: 'replace' | 'keep' | 'skip' | null) => {
          if (done) return
          done = true
          dialog.destroy()
          resolve(choice)
        }
        const dialog = modal.confirm({
          title: t('upload.conflictTitle', { count: conflicts.length }),
          content: [t('upload.conflictText', { names: list(conflicts.map((c) => c.name)), folder }), fixed.length ? t('upload.conflictNoReplace', { names: list(fixed) }) : '']
            .filter(Boolean)
            .join(' '),
          closable: true,
          onCancel: () => finish(null),
          footer: () => (
            <div style={{ display: 'flex', flexWrap: 'wrap', justifyContent: 'flex-end', gap: 8 }}>
              <Button onClick={() => finish('skip')}>{t('upload.conflictSkip')}</Button>
              <Button onClick={() => finish('keep')}>{t('upload.conflictKeepBoth')}</Button>
              <Button type="primary" disabled={fixed.length === conflicts.length} onClick={() => finish('replace')}>
                {t('upload.conflictReplace')}
              </Button>
            </div>
          ),
        })
      }),
    [modal, t],
  )

  const resolveTarget = useCallback((): NamedTarget | null => {
    const explorer = useDriveUi.getState().explorer
    if (explorer) {
      if (!explorer.canUpload) {
        void getMessage().warning(t('upload.noPermissionHere'))
        return null
      }
      return { workspaceId: explorer.workspaceId, folderId: explorer.folderId, name: explorer.name }
    }
    const personal = useAuthStore.getState().user?.personalWorkspaceId
    if (!personal) {
      void getMessage().error(t('upload.noPersonalWorkspace'))
      return null
    }
    return { workspaceId: personal, folderId: null, name: t('menu.myDrive') }
  }, [t])

  const uploadFiles = useCallback(
    (files: PickedFile[], target?: NamedTarget | null) => {
      const tgt = target ?? resolveTarget()
      if (!tgt || files.length === 0) return
      const dest = { workspaceId: tgt.workspaceId, folderId: tgt.folderId }
      const store = useUploadStore.getState()
      // Folder uploads (relative paths) land in new folders: only loose files can meet a file of the same name.
      const loose = files.filter((f) => !f.relativePath)
      void (async () => {
        let conflicts: UploadConflict[] = []
        if (loose.length > 0) {
          try {
            conflicts = await getUploadConflicts(tgt.workspaceId, tgt.folderId, loose.map((f) => f.file.name))
          } catch (e) {
            showApiError(e)
            return
          }
        }
        const taken = new Map(conflicts.map((c) => [c.name.toLowerCase(), c]))
        const choice = taken.size > 0 ? await askConflicts(conflicts, tgt.name) : 'keep'
        if (choice === null) return
        const rest = files.filter((f) => f.relativePath || !taken.has(f.file.name.toLowerCase()))
        const clashing = files.filter((f) => !f.relativePath && taken.has(f.file.name.toLowerCase()))
        // Starts right away; title, description, tags and catalogs are edited later in the file's "Thông tin" panel.
        if (choice === 'keep') store.enqueue([...rest, ...clashing], dest, {})
        else store.enqueue(rest, dest, {})
        if (choice === 'replace')
          for (const f of clashing) {
            const c = taken.get(f.file.name.toLowerCase())!
            // "Replace" = a new version of that file (its history keeps the old content); view-only files become a copy.
            store.enqueue([f], dest, c.canReplace ? { targetFileId: c.fileId } : {})
          }
      })()
    },
    [askConflicts, resolveTarget],
  )

  /** Open the OS file (or folder) chooser, then upload. Call from a click handler. */
  const pickAndUpload = useCallback(
    async (directory: boolean, target?: NamedTarget) => {
      const tgt = target ?? resolveTarget()
      if (!tgt) return
      const files = await pickFiles(directory)
      uploadFiles(files, tgt)
    },
    [resolveTarget, uploadFiles],
  )

  const createFolder = useCallback(
    (target?: NamedTarget) => {
      const tgt = target ?? resolveTarget()
      if (tgt) useDriveUi.getState().openCreateFolder(tgt)
    },
    [resolveTarget],
  )

  return { pickAndUpload, uploadFiles, createFolder }
}
