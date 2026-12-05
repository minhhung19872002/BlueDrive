import { api } from './client'
import { bffSignOut } from './identity'
import type { AuthUser, Branding, UpdateProfileRequest } from '@/types/auth'

/** Ends the BlueDrive session and the BlueID one. */
export async function logout(): Promise<void> {
  bffSignOut()
}

export async function getMe(): Promise<AuthUser> {
  const { data } = await api.get<AuthUser>('/auth/me')
  return data
}

export async function updateProfile(body: UpdateProfileRequest): Promise<void> {
  await api.put('/auth/me', body)
}

export async function getBranding(): Promise<Branding> {
  const { data } = await api.get<Branding>('/auth/branding')
  return data
}
