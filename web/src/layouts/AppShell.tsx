import { useEffect } from 'react'
import VaultWatch from '@/features/drive/vault/VaultWatch'
import { isInDesktopEditors, ooLogin } from '@/features/office/ooDesktop'
import { useMe } from '@/hooks/useMe'
import { useAuthStore } from '@/stores/auth'
import MainLayout from './MainLayout'
import SiteLayout from './SiteLayout'

/**
 * Authenticated root: refreshes the profile (permissions, quota) on app start. Inside ONLYOFFICE Desktop Editors (opened on an editor page
 * by BlueDrive Desktop, signed in through BlueID) BlueDrive also joins "Connected clouds" once the person is known.
 */
export default function AppShell({ sites = false }: { sites?: boolean }) {
  useMe()
  const user = useAuthStore((s) => s.user)
  useEffect(() => {
    if (user && isInDesktopEditors()) ooLogin(user)
  }, [user])
  return (
    <>
      <VaultWatch />
      {sites ? <SiteLayout /> : <MainLayout />}
    </>
  )
}
