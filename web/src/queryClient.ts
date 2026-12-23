import { QueryClient } from '@tanstack/react-query'
import i18n from './i18n'

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: 1,
      refetchOnWindowFocus: false,
      staleTime: 30_000,
    },
  },
})

// Names and notes that come from the server are in the language they were asked for: ask again.
i18n.on('languageChanged', () => void queryClient.invalidateQueries())
