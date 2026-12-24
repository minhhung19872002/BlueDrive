/** GET /auth/me — UserProfileDto. */
export interface AuthUser {
  id: string
  username: string
  fullName: string
  email: string | null
  phone: string | null
  organizationId: string | null
  organizationName: string | null
  position: string | null
  avatarFileId: string | null
  roles: string[]
  permissions: string[]
  quotaBytes: number
  usedBytes: number
  lastLoginAt: string | null
  personalWorkspaceId: string | null
  /** Guest from outside: sees only what is shared with them. */
  isGuest?: boolean
  /** OD-086: not a device of the organisation, which allows only the web there, without downloading. */
  webOnlyDevice?: boolean
}

export interface UpdateProfileRequest {
  fullName: string
  email?: string | null
  phone?: string | null
  position?: string | null
}

export interface Branding {
  appName?: string
  orgName?: string
  logoUrl?: string
  showNationalHeader?: string
}

