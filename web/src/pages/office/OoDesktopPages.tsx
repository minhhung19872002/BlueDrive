import { useEffect } from 'react'
import { Spin } from 'antd'
import { Navigate } from 'react-router-dom'
import { logout as apiLogout } from '@/api/auth'
import { ooLogin, ooLogout } from '@/features/office/ooDesktop'
import { useAuthStore } from '@/stores/auth'

/** "entryPage" of the ONLYOFFICE Desktop Editors provider: once signed in, BlueDrive joins "Connected clouds" and shows the documents. */
export function OoDesktopEntryPage() {
  const user = useAuthStore((s) => s.user)
  useEffect(() => {
    if (user) ooLogin(user)
  }, [user])
  return <Navigate to="/my-drive" replace />
}

/** "extraLogout" of the provider: signs out of BlueDrive and removes it from "Connected clouds". */
export function OoDesktopLogoutPage() {
  const logout = useAuthStore((s) => s.logout)
  useEffect(() => {
    // Removed from "Connected clouds" first: signing out leaves the app (BlueID's sign-out page).
    logout()
    ooLogout()
    void apiLogout()
  }, [logout])
  return <Spin fullscreen />
}
