import { useSyncExternalStore } from 'react'
import { currentPreference, currentResolvedTheme, setPreference, subscribeTheme } from '@/lib/theme'

export function useTheme() {
  const preference = useSyncExternalStore(subscribeTheme, currentPreference, currentPreference)
  const resolved = useSyncExternalStore(subscribeTheme, currentResolvedTheme, currentResolvedTheme)
  return { preference, resolved, setPreference }
}
