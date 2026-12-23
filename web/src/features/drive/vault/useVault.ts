import { useQuery } from '@tanstack/react-query'
import { getVault } from '@/api/vault'
import { qk } from '@/api/queryKeys'
import { useAuthStore } from '@/stores/auth'

/** The person's Personal Vault as this session sees it (OD-013). */
export function useVault() {
  const personal = useAuthStore((s) => s.user?.personalWorkspaceId)
  return useQuery({
    queryKey: qk.vault,
    queryFn: getVault,
    enabled: !!personal,
    // It may have been locked in another tab or on another device.
    refetchOnWindowFocus: 'always',
    refetchInterval: (query) => (query.state.data?.open ? 60_000 : false),
  })
}
