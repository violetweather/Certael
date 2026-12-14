import { useCallback, useSyncExternalStore } from 'react'

export function useMediaQuery(query: string) {
  const subscribe = useCallback((listener: () => void) => {
    const media = window.matchMedia(query)
    media.addEventListener('change', listener)
    return () => media.removeEventListener('change', listener)
  }, [query])
  return useSyncExternalStore(subscribe, () => window.matchMedia(query).matches, () => false)
}

/** Breakpoints shared with the layout (rem, so they follow text zoom). */
export const breakpoints = {
  phone: '(max-width: 39.99rem)',
  narrow: '(max-width: 59.99rem)',
  wide: '(min-width: 80rem)',
}
