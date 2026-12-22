import { api } from './client'
import { downloadFile } from './http'

export type ListTemplate = 'custom' | 'events' | 'issues' | 'assets' | 'onboarding' | 'requests' | 'work_progress'
  | 'content_scheduler' | 'event_itinerary' | 'recruitment' | 'travel_requests'
export type ColumnType =
  | 'text' | 'multiline_text' | 'number' | 'date_time' | 'boolean' | 'choice' | 'multi_choice' | 'person' | 'link' | 'tags' | 'catalog'
  | 'currency' | 'image' | 'lookup' | 'calculated' | 'term' | 'rating' | 'location'
export type ViewKind = 'list' | 'compact' | 'gallery' | 'board' | 'calendar'
export type ItemApproval = 'approved' | 'pending' | 'rejected' | 'draft'
export type RuleTrigger = 'item_created' | 'column_changed' | 'item_deleted' | 'date_reached'
export type RuleAction = 'notify' | 'set_value'
export type FilterOp = 'eq' | 'ne' | 'contains' | 'gt' | 'ge' | 'lt' | 'le' | 'empty' | 'notempty' | 'in'

export interface ListSettings {
  versioning: boolean
  versionLimit: number
  attachments: boolean
  contentApproval: boolean
  comments: boolean
  showInNavigation: boolean
  itemRead: 'all' | 'own'
  itemEdit: 'all' | 'own'
  validation?: string | null
  validationMessage?: string | null
  formToken?: string | null
}

export interface ListRights {
  view: boolean
  addItems: boolean
  editItems: boolean
  deleteItems: boolean
  manage: boolean
  approve: boolean
  managePermissions: boolean
  viewDrafts: boolean
}

export interface SiteListInfo {
  id: string
  siteId: string
  siteAlias: string
  title: string
  description?: string | null
  template: ListTemplate
  settings: ListSettings
  itemCount: number
  createdAt: string
  updatedAt?: string | null
  rights: ListRights
}

export interface ListSummary {
  id: string
  title: string
  description?: string | null
  template: ListTemplate
  itemCount: number
  updatedAt?: string | null
  showInNavigation: boolean
}

export interface ColumnFormat {
  choiceColors?: Record<string, string>
  choiceIcons?: Record<string, string>
  dataBar?: { max: number; color: string }
  overdue?: string
}

export interface ListColumn {
  id: string
  name: string
  key: string
  type: ColumnType
  required: boolean
  unique: boolean
  defaultValue?: unknown
  validation?: string | null
  validationMessage?: string | null
  choices: string[]
  catalogId?: string | null
  sortOrder: number
  description?: string | null
  format?: ColumnFormat | null
  isIndexed: boolean
  titleTranslations?: Record<string, string> | null
  formula?: string | null
  resultType?: ColumnType | null
  lookupListId?: string | null
  lookupColumn?: string | null
  lookupExtra: string[]
  lookupDelete: 'restrict' | 'cascade'
  termSetId?: string | null
  multi: boolean
  currency?: string | null
  hidden: boolean
  system: boolean
}

export type ColumnInput = Omit<ListColumn, 'id' | 'key' | 'system' | 'sortOrder'> & { sortOrder?: number }

export interface ListFilter {
  column: string
  op: FilterOp
  value?: unknown
}

export interface RowFormatRule {
  column: string
  op: FilterOp | 'overdue'
  value?: unknown
  color: string
}

export interface ListView {
  id: string
  name: string
  kind: ViewKind
  personal: boolean
  isDefault: boolean
  columns: string[]
  sortBy?: string | null
  sortDescending: boolean
  /** S-403: "then by" — a second sort column. */
  sortBy2?: string | null
  sortDescending2?: boolean
  filters: ListFilter[]
  groupBy?: string | null
  groupBy2?: string | null
  groupDescending: boolean
  boardColumn?: string | null
  calendarStart?: string | null
  calendarEnd?: string | null
  card?: { image?: string; fields?: string[] } | null
  totals?: Record<string, 'count' | 'sum' | 'avg' | 'min' | 'max'> | null
  format?: { rows: RowFormatRule[] } | null
  sortOrder: number
}

export type ViewInput = Omit<ListView, 'id' | 'sortOrder'>

export interface PersonRef {
  id: string
  name: string
}

export interface ListItem {
  id: string
  number: number
  values: Record<string, unknown>
  version: number
  approvalStatus: ItemApproval
  createdBy?: PersonRef | null
  createdAt: string
  modifiedBy?: PersonRef | null
  modifiedAt?: string | null
  attachments: number
  canEdit: boolean
  canDelete: boolean
  hasUniquePermissions: boolean
}

export interface ListGroup {
  value: string | null
  count: number
  children?: ListGroup[] | null
}

export interface ItemsPage {
  items: ListItem[]
  total: number
  page: number
  pageSize: number
  nextCursor?: string | null
  groups?: ListGroup[] | null
  totals?: Record<string, number | null> | null
  lookups: Record<string, Record<string, unknown>>
  people: Record<string, string>
  totalIsLowerBound: boolean
  groupsAreLowerBounds: boolean
  terms?: Record<string, string> | null
  /** More rows follow, read by page number (grouped views, two sort columns) instead of a cursor. */
  pagedByNumber?: boolean
}

export interface ItemsQuery {
  viewId?: string | null
  filters?: ListFilter[]
  sortBy?: string | null
  sortDescending?: boolean | null
  search?: string | null
  cursor?: string | null
  page?: number
  pageSize?: number
  includeTotal?: boolean
  ignoreViewFilters?: boolean
  noGroups?: boolean
}

export interface ItemVersion {
  id: string
  label: string
  values: Record<string, unknown>
  modifiedBy?: PersonRef | null
  modifiedAt: string
  current: boolean
}

export interface Attachment {
  id: string
  fileName: string
  contentType: string
  sizeBytes: number
  createdBy?: PersonRef | null
  createdAt: string
}

export interface ListRule {
  id: string
  name?: string | null
  trigger: RuleTrigger
  condition: { column?: string; equals?: unknown; offsetDays?: number }
  action: RuleAction
  recipients: { userIds?: string[]; personColumn?: string; email?: boolean; column?: string; value?: unknown }
  enabled: boolean
  personal: boolean
}

export interface FormLayout {
  sections?: { title: string; columns: string[] }[]
  conditions?: Record<string, string>
  header?: string
  footer?: string
}

export interface ListForm {
  layout: FormLayout | null
  columns: ListColumn[]
  listTitle: string
}

export interface PublicForm {
  listTitle: string
  siteTitle: string
  layout: FormLayout | null
  columns: ListColumn[]
}

export interface ListTemplateInfo {
  template: ListTemplate
  name: string
  description: string
  columns: string[]
}

export interface ImportGuess {
  header: string
  type: ColumnType
  samples: string[]
  choices: string[]
}

export interface ImportPreview {
  columns: ImportGuess[]
  rowCount: number
  notes: string[]
}

export interface ImportResult {
  listId: string
  imported: number
  errors: { row: number; message: string }[]
}

export interface LookupOption {
  id: string
  number: number
  title: string
}

export interface DeletedItem {
  id: string
  number: number
  title: string
  deletedBy?: PersonRef | null
  deletedAt: string
}

export const listKeys = {
  all: ['lists'] as const,
  site: (siteId: string) => ['lists', 'site', siteId] as const,
  list: (id: string) => ['lists', id] as const,
  columns: (id: string) => ['lists', id, 'columns'] as const,
  views: (id: string) => ['lists', id, 'views'] as const,
  items: (id: string) => ['lists', id, 'items'] as const,
  item: (id: string) => ['list-items', id] as const,
  form: (id: string) => ['lists', id, 'form'] as const,
  rules: (id: string) => ['lists', id, 'rules'] as const,
}

export const listTemplates = async (language: string) => (await api.get<ListTemplateInfo[]>('/list-templates', { params: { language } })).data
export const siteLists = async (siteId: string) => (await api.get<ListSummary[]>(`/sites/${siteId}/lists`)).data
export const deletedSiteLists = async (siteId: string) => (await api.get<ListSummary[]>(`/sites/${siteId}/lists/deleted`)).data
/** The caller's deleted personal lists; `updatedAt` is when each was deleted, as in `deletedSiteLists`. */
export const deletedPersonalLists = async () => (await api.get<ListSummary[]>('/lists/personal/deleted')).data
export const createList = async (siteId: string, body: { title: string; description?: string; template: ListTemplate; copyFromListId?: string; showInNavigation?: boolean }) =>
  (await api.post<{ id: string }>(`/sites/${siteId}/lists`, body)).data.id

export async function previewImport(file: File, listId?: string, siteId?: string) {
  const form = new FormData()
  form.append('file', file)
  const url = listId ? `/lists/${listId}/import/preview` : `/sites/${siteId}/lists/import/preview`
  return (await api.post<ImportPreview>(url, form)).data
}

export async function createListFromFile(siteId: string, file: File, title: string, columns: { header: string; name: string; type: ColumnType; isTitle: boolean }[]) {
  const form = new FormData()
  form.append('file', file)
  form.append('title', title)
  form.append('columns', JSON.stringify(columns))
  return (await api.post<ImportResult>(`/sites/${siteId}/lists/import`, form)).data
}

export async function importItems(listId: string, file: File, mapping: Record<string, string>) {
  const form = new FormData()
  form.append('file', file)
  form.append('mapping', JSON.stringify(mapping))
  return (await api.post<ImportResult>(`/lists/${listId}/import`, form)).data
}

export const getList = async (id: string) => (await api.get<SiteListInfo>(`/lists/${id}`)).data
export const updateList = async (id: string, body: { title: string; description?: string | null; settings: ListSettings }) => {
  await api.put(`/lists/${id}`, body)
}
export const deleteList = async (id: string) => {
  await api.delete(`/lists/${id}`)
}
export const restoreList = async (id: string) => {
  await api.post(`/lists/${id}/restore`)
}
export const setFormLink = async (id: string, enabled: boolean) => (await api.post<{ token: string | null }>(`/lists/${id}/form-link`, { enabled })).data.token

export const listColumns = async (id: string) => (await api.get<ListColumn[]>(`/lists/${id}/columns`)).data
export const saveColumn = async (listId: string, column: ColumnInput, columnId?: string) =>
  columnId ? (await api.put<{ id: string }>(`/lists/${listId}/columns/${columnId}`, column)).data.id : (await api.post<{ id: string }>(`/lists/${listId}/columns`, column)).data.id
export const deleteColumn = async (listId: string, columnId: string) => {
  await api.delete(`/lists/${listId}/columns/${columnId}`)
}
export const reorderColumns = async (listId: string, order: string[]) => {
  await api.put(`/lists/${listId}/columns/order`, { order })
}
export const lookupOptions = async (listId: string, key: string, query: string) =>
  (await api.get<LookupOption[]>(`/lists/${listId}/columns/${key}/lookup`, { params: { query: query || undefined } })).data

export const listViews = async (id: string) => (await api.get<ListView[]>(`/lists/${id}/views`)).data
export const saveView = async (listId: string, view: ViewInput, viewId?: string) =>
  viewId ? (await api.put<{ id: string }>(`/lists/${listId}/views/${viewId}`, view)).data.id : (await api.post<{ id: string }>(`/lists/${listId}/views`, view)).data.id
export const deleteView = async (listId: string, viewId: string) => {
  await api.delete(`/lists/${listId}/views/${viewId}`)
}

export const queryItems = async (listId: string, q: ItemsQuery) => (await api.post<ItemsPage>(`/lists/${listId}/items/query`, q)).data
export const createItem = async (listId: string, values: Record<string, unknown>) => (await api.post<ListItem>(`/lists/${listId}/items`, { values })).data
export const updateItem = async (id: string, values: Record<string, unknown>) => (await api.patch<ListItem>(`/list-items/${id}`, { values })).data
export const bulkUpdate = async (listId: string, items: { id: string; values: Record<string, unknown> }[]) => {
  await api.patch(`/lists/${listId}/items`, { items })
}
export const deleteItems = async (listId: string, ids: string[]) => {
  await api.post(`/lists/${listId}/items/delete`, { ids })
}
export const deletedItems = async (listId: string) => (await api.get<DeletedItem[]>(`/lists/${listId}/items/deleted`)).data
export const restoreItems = async (listId: string, ids: string[]) => {
  await api.post(`/lists/${listId}/items/restore`, { ids })
}
export const getItem = async (id: string) => (await api.get<ItemsPage>(`/list-items/${id}`)).data
export const itemVersions = async (id: string) => (await api.get<ItemVersion[]>(`/list-items/${id}/versions`)).data
export const restoreItemVersion = async (id: string, versionId: string) => {
  await api.post(`/list-items/${id}/versions/${versionId}/restore`)
}
export const decideItem = async (id: string, approve: boolean, comment?: string) => {
  await api.post(`/list-items/${id}/decision`, { approve, comment })
}
export const itemAttachments = async (id: string) => (await api.get<Attachment[]>(`/list-items/${id}/attachments`)).data
export async function addAttachment(id: string, file: File) {
  const form = new FormData()
  form.append('file', file)
  return (await api.post<Attachment>(`/list-items/${id}/attachments`, form)).data
}
export const downloadAttachment = (itemId: string, attachment: Attachment) => downloadFile(`/list-items/${itemId}/attachments/${attachment.id}`, undefined, attachment.fileName)
export const deleteAttachment = async (itemId: string, attachmentId: string) => {
  await api.delete(`/list-items/${itemId}/attachments/${attachmentId}`)
}

export async function exportList(listId: string, body: { viewId?: string | null; filters?: ListFilter[]; search?: string | null; format: 'xlsx' | 'csv' }) {
  const r = await api.post(`/lists/${listId}/export`, body, { responseType: 'blob' })
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(String(r.headers['content-disposition'] ?? ''))?.[1]
  return { blob: r.data as Blob, fileName: name ? decodeURIComponent(name) : `list.${body.format}` }
}

export const getForm = async (id: string) => (await api.get<ListForm>(`/lists/${id}/form`)).data
export const saveForm = async (id: string, layout: FormLayout) => {
  await api.put(`/lists/${id}/form`, layout)
}
export const evaluateForm = async (id: string, values: Record<string, unknown>) =>
  (await api.post<{ visible: Record<string, boolean>; calculated: Record<string, unknown> }>(`/lists/${id}/form/evaluate`, { values })).data

export const listRules = async (id: string) => (await api.get<ListRule[]>(`/lists/${id}/rules`)).data
export const saveRule = async (listId: string, rule: Omit<ListRule, 'id'>, ruleId?: string) =>
  ruleId ? (await api.put<{ id: string }>(`/lists/${listId}/rules/${ruleId}`, rule)).data.id : (await api.post<{ id: string }>(`/lists/${listId}/rules`, rule)).data.id
export const deleteRule = async (listId: string, ruleId: string) => {
  await api.delete(`/lists/${listId}/rules/${ruleId}`)
}

export const publicForm = async (token: string) => (await api.get<PublicForm>(`/list-forms/${token}`)).data
export const submitPublicForm = async (token: string, values: Record<string, unknown>) =>
  (await api.post<{ number: number }>(`/list-forms/${token}`, { values })).data.number

export const itemComments = async (id: string) => (await api.get<import('@/types/collab').CommentDto[]>(`/list-items/${id}/comments`)).data
export const addItemComment = async (id: string, content: string, mentions: string[]) =>
  (await api.post<import('@/types/collab').CommentDto>(`/list-items/${id}/comments`, { content, mentions })).data

/** "Danh sách của tôi" (SP-230): lists opened lately, from every site. */
export interface RecentList {
  id: string
  title: string
  description: string | null
  template: ListTemplate
  itemCount: number
  updatedAt: string | null
  siteId: string
  siteTitle: string
  siteAlias: string
  visitedAt: string | null
  isFavorite: boolean
  /** A personal list (SP-231): `siteTitle` is the name of the person it belongs to. */
  isPersonal: boolean
}

export const PERSONAL_LISTS_KEY = ['lists', 'personal'] as const

export async function listPersonalLists(): Promise<RecentList[]> {
  const { data } = await api.get<RecentList[]>('/lists/personal')
  return data
}

/** Where the caller's personal lists live, made on the first call. */
export async function ensurePersonalSite(language: string): Promise<{ id: string; alias: string }> {
  const { data } = await api.post<{ id: string; alias: string }>('/lists/personal/site', { language })
  return data
}

export async function listRecentLists(take = 30): Promise<RecentList[]> {
  const { data } = await api.get<RecentList[]>('/lists/recent', { params: { take } })
  return data
}

/** The list screen was opened (feeds "Danh sách của tôi"). */
export async function visitList(id: string): Promise<void> {
  await api.post(`/lists/${id}/visit`)
}

export const FAVORITE_LISTS_KEY = ['lists', 'favorites'] as const

export async function listFavoriteLists(): Promise<RecentList[]> {
  const { data } = await api.get<RecentList[]>('/lists/favorites')
  return data
}

export async function setListFavorite(id: string, favorite: boolean): Promise<void> {
  await api.put(`/lists/${id}/favorite`, { favorite })
}
