import { api } from './client'
import { cleanParams, downloadFile } from './http'
import type {
  OrganizationDto,
  OrganizationFilter,
  OrganizationTreeNode,
  OrganizationType,
} from '@/types/admin'
import type { ExportFormat, Paged, PageParams } from '@/types/common'

/**
 * Query-string enum binding on the server uses Enum.Parse (PascalCase names), unlike the JSON body
 * which uses snake_case. Map the UI value accordingly.
 */
const TYPE_QUERY: Record<OrganizationType, string> = { don_vi: 'DonVi', phong_ban: 'PhongBan' }

function toQuery(filter: OrganizationFilter & PageParams) {
  return cleanParams({ ...filter, type: filter.type ? TYPE_QUERY[filter.type] : undefined })
}

export async function listOrganizations(params: OrganizationFilter & PageParams): Promise<Paged<OrganizationDto>> {
  const { data } = await api.get<Paged<OrganizationDto>>('/organizations', { params: toQuery(params) })
  return data
}

export async function getOrganizationTree(includeInactive = true): Promise<OrganizationTreeNode[]> {
  const { data } = await api.get<OrganizationTreeNode[]>('/organizations/tree', { params: { includeInactive } })
  return data
}

export async function getOrganization(id: string): Promise<OrganizationDto> {
  const { data } = await api.get<OrganizationDto>(`/organizations/${id}`)
  return data
}

export function exportOrganizations(filter: OrganizationFilter, format: ExportFormat): Promise<void> {
  return downloadFile('/organizations/export', { ...toQuery(filter), format }, `don-vi.${format}`)
}
