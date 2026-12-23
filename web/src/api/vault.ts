import { isAxiosError } from 'axios'
import { api } from './client'

/** OD-013 Personal Vault: a second drive that opens only after signing in again with two steps. */
export interface Vault {
  /** Null until the person sets their vault up. */
  workspaceId: string | null
  open: boolean
  /** When it locks by itself, while it is open in this session. */
  expiresAt: string | null
}

export async function getVault(): Promise<Vault> {
  const { data } = await api.get<Vault>('/vault')
  return data
}

export async function openVault(): Promise<Vault> {
  const { data } = await api.post<Vault>('/vault/open')
  return data
}

export async function extendVault(): Promise<Vault> {
  const { data } = await api.post<Vault>('/vault/extend')
  return data
}

export async function lockVault(): Promise<Vault> {
  const { data } = await api.post<Vault>('/vault/lock')
  return data
}

/** The API wants a fresh sign-in with two steps before it opens the vault. */
export const needsVaultSignIn = (error: unknown): boolean =>
  isAxiosError<{ code?: string }>(error) && error.response?.data?.code === 'vault_sign_in'

/** To BlueID for a new sign-in with two steps, back on the vault page, which then opens it. */
export function signInForVault(): void {
  window.location.assign(`/api/v1/auth/signin?${new URLSearchParams({ twoSteps: 'true', returnUrl: '/vault?open=1' }).toString()}`)
}
