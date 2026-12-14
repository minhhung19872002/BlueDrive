import axios, { type AxiosError } from 'axios'
import i18n from '@/i18n'
import { bffSignIn, claimsFromChallenge, CSRF_HEADER } from './identity'

export const API_BASE_URL = '/api/v1'

export const api = axios.create({ baseURL: API_BASE_URL })

// The session is the HttpOnly cookie of the BlueDrive server (BlueID through the BFF); writes carry the CSRF header.
// Accept-Language is the language chosen in the app (not the browser's), so server messages follow it.
api.interceptors.request.use((config) => {
  config.headers.set(CSRF_HEADER, '1')
  config.headers.set('Accept-Language', i18n.language === 'vi' ? 'vi' : 'en')
  return config
})

api.interceptors.response.use(
  (response) => response,
  (error: AxiosError) => {
    // No refresh in the browser: the server holds the tokens. A 401 means the session ended (or BlueID asks for a new sign-in).
    if (error.response?.status === 401) bffSignIn(claimsFromChallenge(error.response.headers['www-authenticate'] as string | undefined))
    return Promise.reject(error)
  },
)
