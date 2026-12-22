import { api } from './client'

export type SearchKind = 'page' | 'news' | 'list_item' | 'file' | 'image' | 'site' | 'person'

export interface SearchResult {
  kind: SearchKind
  id: string
  title: string
  titleHtml?: string | null
  snippet?: string | null
  url: string
  siteId?: string | null
  siteTitle?: string | null
  authorName?: string | null
  modifiedAt?: string | null
  extension?: string | null
}

export type SearchAnswerKind = 'bookmark' | 'qna' | 'acronym'

export interface SearchBookmark {
  id: string
  title: string
  url: string
  description?: string | null
  /** SP-256: a question with its answer (title, description) or an acronym (title, standsFor). */
  kind: SearchAnswerKind
  standsFor?: string | null
  keywords: string[]
  audiences: string[]
  validFrom?: string | null
  validTo?: string | null
}

export interface SearchVertical {
  id?: string | null
  key: string
  name: string
  kinds: SearchKind[]
  queryTemplate?: string | null
  builtIn: boolean
}

export interface SearchRefiner {
  value: string
  label: string
  count: number
}

export interface UnifiedSearchResult {
  results: SearchResult[]
  total: number
  bookmarks: SearchBookmark[]
  refiners: Record<string, SearchRefiner[]>
  verticals: SearchVertical[]
  page: number
  pageSize: number
}

export interface UnifiedSearchQuery {
  q: string
  scope?: 'site' | 'hub' | 'all'
  siteId?: string
  vertical?: string
  kinds?: string[]
  siteFilter?: string[]
  authorId?: string
  modifiedFrom?: string
  modifiedTo?: string
  sort?: 'relevance' | 'modified'
  page?: number
  pageSize?: number
}

export interface SearchSuggestion {
  kind: SearchKind
  id: string
  title: string
  url: string
}

export const unifiedSearch = (query: UnifiedSearchQuery) => api.post<UnifiedSearchResult>('/search/all', query).then((r) => r.data)
export const searchSuggest = (q: string) => api.get<SearchSuggestion[]>('/search/suggest', { params: { q } }).then((r) => r.data)
export const searchVerticals = (siteId?: string) => api.get<SearchVertical[]>('/search/verticals', { params: { siteId } }).then((r) => r.data)
export const saveVertical = (v: { id?: string | null; siteId?: string | null; name: string; kinds: string[]; queryTemplate?: string | null; sortOrder?: number }) =>
  (v.id ? api.put(`/search/verticals/${v.id}`, v) : api.post('/search/verticals', v)).then((r) => r.data as { id: string })
export const deleteVertical = (id: string) => api.delete(`/search/verticals/${id}`)
export const searchBookmarks = () => api.get<SearchBookmark[]>('/search/bookmarks').then((r) => r.data)
export const saveBookmark = (b: Omit<SearchBookmark, 'id'> & { id?: string }) =>
  (b.id ? api.put(`/search/bookmarks/${b.id}`, b) : api.post('/search/bookmarks', b)).then((r) => r.data as { id: string })
export const deleteBookmark = (id: string) => api.delete(`/search/bookmarks/${id}`)
export const reindexSearch = () => api.post<{ indexed: number }>('/search/reindex').then((r) => r.data)
