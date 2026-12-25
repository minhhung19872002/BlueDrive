import { useEffect, type ReactNode } from 'react'
import PageLoading from '@/components/PageLoading'
import { useEntitlements } from '@/features/sites/hooks'
import { driveUrl } from '@/api/identity'

/** The same page (path, query, anchor) at another address of the product, in place of this one in the history. */
function Leave({ to }: { to: string }) {
  useEffect(() => {
    const { pathname, search, hash } = window.location
    window.location.replace(`${to}${pathname}${search}${hash}`)
  }, [to])
  return <PageLoading />
}

/** On BlueSite's address: a screen that belongs to BlueDrive opens there. */
export function ToDrive() {
  return <Leave to={driveUrl()} />
}

/** On BlueDrive's address: a site opens at the organisation's BlueSite address when it has one (links sent before keep working). */
export function ToSites({ children }: { children: ReactNode }) {
  const entitlements = useEntitlements()
  if (entitlements.isLoading) return <PageLoading />
  return entitlements.data?.sitesUrl ? <Leave to={entitlements.data.sitesUrl} /> : <>{children}</>
}
