import type { AuditAction } from '@/types/collab'

/** Timeline dot colour of an activity line (group workspace history, a file's activity). */
export const ACTION_COLORS: Partial<Record<AuditAction, string>> = {
  upload: 'green',
  create: 'green',
  edit: 'blue',
  rename: 'blue',
  move: 'blue',
  copy: 'blue',
  version_restore: 'purple',
  restore: 'purple',
  comment: 'cyan',
  share: 'cyan',
  unshare: 'gray',
  approve: 'green',
  reject: 'red',
  delete: 'red',
  purge: 'red',
  permission_change: 'orange',
}
