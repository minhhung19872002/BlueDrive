import { api } from './client'
import type { Photo } from './drive'

/** OD-010: an album of photos of its owner's "My files". */
export interface PhotoAlbum {
  id: string
  name: string
  count: number
  coverUrl?: string | null
  isMine: boolean
  ownerName: string
  /** People it is shared with (the owner's view only). */
  sharedWith: number
  createdAt: string
}

export interface PhotoAlbumDetail {
  album: PhotoAlbum
  members: { id: string; name: string }[]
  photos: Photo[]
}

interface AlbumAccess {
  more: boolean
  refused: number
}

/** One call gives or takes back access for a few seconds; the rest is asked for until nothing is left. Answers how many photos may not be shared. */
async function settle(id: string, first: AlbumAccess): Promise<number> {
  let access = first
  while (access.more) access = (await api.post<AlbumAccess>(`/photos/albums/${id}/access`)).data
  return access.refused
}

export const listAlbums = () => api.get<PhotoAlbum[]>('/photos/albums').then((r) => r.data)
export const getAlbum = (id: string) => api.get<PhotoAlbumDetail>(`/photos/albums/${id}`).then((r) => r.data)
export const createAlbum = (name: string, fileIds: string[]) => api.post<{ id: string }>('/photos/albums', { name, fileIds }).then((r) => r.data.id)
export const updateAlbum = (id: string, change: { name?: string; coverFileId?: string }) => api.put(`/photos/albums/${id}`, change)
export const deleteAlbum = async (id: string) => settle(id, (await api.delete<AlbumAccess>(`/photos/albums/${id}`)).data)
export const addToAlbum = async (id: string, fileIds: string[]) => settle(id, (await api.post<AlbumAccess>(`/photos/albums/${id}/photos`, { fileIds })).data)
export const removeFromAlbum = async (id: string, fileIds: string[]) => settle(id, (await api.post<AlbumAccess>(`/photos/albums/${id}/photos/remove`, { fileIds })).data)
export const shareAlbum = async (id: string, userIds: string[]) => settle(id, (await api.put<AlbumAccess>(`/photos/albums/${id}/members`, { userIds })).data)
