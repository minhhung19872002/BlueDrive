import { useQuery } from '@tanstack/react-query'
import { getEntitlements, getSiteByAlias, siteKeys } from '@/api/sites'

/** BlueSite licence of the signed-in person (spec 0.3): without it, no entry point is shown. */
export function useEntitlements() {
  return useQuery({ queryKey: siteKeys.entitlements, queryFn: getEntitlements, staleTime: 5 * 60_000 })
}

export function useSiteByAlias(alias: string) {
  return useQuery({ queryKey: siteKeys.byAlias(alias), queryFn: () => getSiteByAlias(alias), enabled: !!alias, retry: 0 })
}
