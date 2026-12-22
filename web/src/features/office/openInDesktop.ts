import { createDesktopLink } from '@/api/office'
import i18n from '@/i18n'
import { showApiError } from '@/api/errors'
import { getMessage } from '@/utils/antdStatic'

/** Hands the file to Word, Excel or PowerPoint on the computer. The browser cannot tell whether the program is there: the message says what to do. */
export async function openInDesktopApp(fileId: string, app: string): Promise<void> {
  try {
    const link = await createDesktopLink(fileId)
    void getMessage().info(i18n.t(link.canEdit ? 'desktopOffice.opening' : 'desktopOffice.openingReadOnly', { app }), 8)
    window.location.href = link.uri
  } catch (error) {
    showApiError(error)
  }
}
