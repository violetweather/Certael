import { QueryClient } from '@tanstack/react-query'
import { ApiError } from '@/api'

/**
 * Query defaults chosen to avoid refetch storms:
 * - data stays fresh for 30 s, so switching views or tabs reuses it;
 * - no refetch on window focus; views that need live counts poll explicitly;
 * - one retry for network or server errors, none for 4xx answers.
 */
export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        gcTime: 5 * 60_000,
        refetchOnWindowFocus: false,
        retry: (failures, error) => failures < 1
          && !(error instanceof ApiError && error.status >= 400 && error.status < 500),
      },
      mutations: { retry: false },
    },
  })
}
