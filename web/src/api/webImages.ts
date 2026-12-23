import { api } from './client'

/** Pictures from the web for the image picker (SP-092); everything goes through our server. */
export interface WebImage {
  id: number
  title: string
  creator?: string | null
  license: string
  pageUrl: string
  width: number
  height: number
  thumbnailUrl: string
}

export interface WebImageResults {
  items: WebImage[]
  next?: number | null
}

export const webImagesStatus = () => api.get<{ enabled: boolean }>('/web-images/status').then((r) => r.data)
export const searchWebImages = (text: string, offset: number) => api.get<WebImageResults>('/web-images', { params: { text, offset } }).then((r) => r.data)
export const webImageContent = (id: number) => api.get<Blob>(`/web-images/${id}/content`, { responseType: 'blob' }).then((r) => r.data)
export const webImageThumbnail = (image: WebImage) => `/api/v1/web-images/thumbnail?url=${encodeURIComponent(image.thumbnailUrl)}`
