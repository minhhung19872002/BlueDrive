import { useState, type ReactNode } from 'react'
import { FileAddOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { DriveTarget } from '@/types/drive'
import type { NewMenuExtension } from '../explorer/types'
import TemplatePickerModal from './MyTemplates'

/** "New › From a template" of My files (OD-033): files the person saved as templates, copied into the folder shown. */
export function useMyTemplatesNew(): { extension: NewMenuExtension; dialog: ReactNode } {
  const { t } = useTranslation()
  const [target, setTarget] = useState<DriveTarget | null>(null)
  return {
    extension: { key: 'my-template', icon: <FileAddOutlined />, label: t('myTemplates.menu'), onClick: (tg) => setTarget(tg) },
    dialog: target ? <TemplatePickerModal target={target} onClose={() => setTarget(null)} /> : null,
  }
}
