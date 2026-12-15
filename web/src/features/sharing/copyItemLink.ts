import { getItemSharingPolicy, listPermissionLevels } from '@/api/permissions'
import { absoluteShareUrl, createShareLink, listShareLinks } from '@/api/sharing'
import type { ResourceType, ShareLink, ShareLinkScope } from '@/types/sharing'
import { copyText } from '@/utils/clipboard'

export interface CopiedLink {
  url: string
  scope: ShareLinkScope
  allowEdit: boolean
  /** True when the command made the link (it did not exist before). */
  created: boolean
}

/**
 * OneDrive's "Copy link": the item's link in one step, without the share dialog. The newest working link is reused; when there is none,
 * a new one is made with the organisation's default (share.default_link_scope / share.default_link_level, already narrowed by the
 * server to what this person may make here) — the same link the "Chia sẻ" dialog offers. Returns null when the clipboard refused it.
 */
export async function copyItemLink(resourceType: ResourceType, resourceId: string): Promise<CopiedLink | null> {
  const links = await listShareLinks(resourceType, resourceId)
  const existing: ShareLink | undefined = [...links]
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt))
    .find((l) => l.status === 'active' && !!l.url)
  let link = existing
  if (!link) {
    const [policy, levels] = await Promise.all([getItemSharingPolicy(resourceId), listPermissionLevels()])
    const scope = policy.defaultLinkScope
    const edit = scope !== 'existing' && policy.defaultLinkLevel === 'edit'
    const levelId = scope === 'existing' ? null : (levels.find((l) => l.code === (edit ? 'editor' : 'viewer'))?.id ?? null)
    link = await createShareLink({
      resourceType,
      resourceId,
      allowDownload: true,
      allowEdit: edit,
      requireLogin: scope !== 'anyone',
      scope,
      levelId,
      people: [],
      expiresAt: null,
      maxAccessCount: null,
    })
  }
  const url = absoluteShareUrl(link.url)
  if (!(await copyText(url))) return null
  return { url, scope: link.scope, allowEdit: link.allowEdit, created: !existing }
}
