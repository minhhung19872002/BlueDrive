import { listLibraries } from '@/api/libraries'

/** The default library of a workspace: in My files, where its templates live (OD-033). */
export async function defaultLibraryId(workspaceId: string): Promise<string> {
  const libraries = await listLibraries(workspaceId)
  return (libraries.find((l) => l.isDefault) ?? libraries[0]).id
}

export const templatesKey = (workspaceId: string) => ['my-templates', workspaceId] as const
