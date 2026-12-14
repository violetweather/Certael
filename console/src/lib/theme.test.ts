import { describe, expect, it } from 'vitest'
import { parsePreference, resolveTheme, toggledPreference } from './theme'

describe('theme preference', () => {
  it('accepts only known stored values', () => {
    expect(parsePreference('dark')).toBe('dark')
    expect(parsePreference('light')).toBe('light')
    expect(parsePreference('system')).toBe('system')
    expect(parsePreference('neon')).toBe('system')
    expect(parsePreference(null)).toBe('system')
  })

  it('follows the operating system only without a manual choice', () => {
    expect(resolveTheme('system', true)).toBe('light')
    expect(resolveTheme('system', false)).toBe('dark')
    expect(resolveTheme('dark', true)).toBe('dark')
    expect(resolveTheme('light', false)).toBe('light')
  })

  it('toggles to the opposite of what is showing', () => {
    expect(toggledPreference('dark')).toBe('light')
    expect(toggledPreference('light')).toBe('dark')
  })
})
