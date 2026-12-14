/**
 * Theme preference. "system" follows prefers-color-scheme; "dark" and
 * "light" are manual choices persisted in localStorage. The resolved scheme
 * is applied as a class on <html>; tokens follow through light-dark().
 * Pure helpers are covered by theme.test.ts.
 */
export type ThemePreference = 'system' | 'dark' | 'light'
export type ResolvedTheme = 'dark' | 'light'

export const THEME_STORAGE_KEY = 'certael.theme'

export function parsePreference(value: string | null | undefined): ThemePreference {
  return value === 'dark' || value === 'light' || value === 'system' ? value : 'system'
}

export function resolveTheme(preference: ThemePreference, systemPrefersLight: boolean): ResolvedTheme {
  if (preference === 'system') return systemPrefersLight ? 'light' : 'dark'
  return preference
}

/** The opposite of what is showing now, used by the one-press toggle. */
export function toggledPreference(current: ResolvedTheme): ThemePreference {
  return current === 'dark' ? 'light' : 'dark'
}

function storage(): Storage | null {
  try { return window.localStorage } catch { return null }
}

export function readPreference(): ThemePreference {
  return parsePreference(storage()?.getItem(THEME_STORAGE_KEY))
}

function systemPrefersLight() {
  return typeof window !== 'undefined' && window.matchMedia?.('(prefers-color-scheme: light)').matches
}

const listeners = new Set<() => void>()
let preference: ThemePreference = 'system'

/** Applies the preference to <html>. Called once from main.tsx before the first render. */
export function applyTheme(next: ThemePreference = readPreference()) {
  preference = next
  const root = document.documentElement
  root.classList.toggle('dark', next === 'dark')
  root.classList.toggle('light', next === 'light')
  const resolved = resolveTheme(next, systemPrefersLight())
  document.querySelector('meta[name="theme-color"]:not([media])')
    ?.setAttribute('content', resolved === 'dark' ? '#0b0c10' : '#f8f8fa')
  listeners.forEach(listener => listener())
}

export function setPreference(next: ThemePreference) {
  const store = storage()
  if (next === 'system') store?.removeItem(THEME_STORAGE_KEY)
  else store?.setItem(THEME_STORAGE_KEY, next)
  applyTheme(next)
}

export function currentPreference() { return preference }
export function currentResolvedTheme(): ResolvedTheme { return resolveTheme(preference, systemPrefersLight()) }

export function subscribeTheme(listener: () => void) {
  listeners.add(listener)
  const media = window.matchMedia?.('(prefers-color-scheme: light)')
  media?.addEventListener('change', listener)
  return () => { listeners.delete(listener); media?.removeEventListener('change', listener) }
}
