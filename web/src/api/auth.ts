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

/** Which emails the signed-in person gets (OD-171); in-app notifications are always on. */
export interface NotificationPreferences {
  emailOnShare: boolean
  /** Email when many items were deleted from my files (OD-178). */
  emailOnMassDelete: boolean
  /** Email when someone else edited a file of mine (OD-170). */
  emailOnSharedEdit: boolean
  /** A morning email of the notifications not read yet (off unless turned on). */
  dailyDigest: boolean
}

export async function getNotificationPreferences(): Promise<NotificationPreferences> {
  const { data } = await api.get<NotificationPreferences>('/auth/me/notification-preferences')
  return data
}

export async function saveNotificationPreferences(body: NotificationPreferences): Promise<NotificationPreferences> {
  const { data } = await api.put<NotificationPreferences>('/auth/me/notification-preferences', body)
  return data
}
