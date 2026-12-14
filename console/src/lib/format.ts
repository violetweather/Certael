/** Formatting helpers for machine values and times. Pure; covered by format.test.ts. */

/** Last 12 hex characters of an ID, uppercase: 00000000-...-000000000001 -> 000000000001. */
export function shortId(value: string) {
  return value.replaceAll('-', '').slice(-12).toUpperCase()
}

/** Shortened digest for aligned columns; the full value goes in a title or tooltip. */
export function shortDigest(value: string) {
  const text = value.replaceAll('=', '')
  return text.length > 18 ? `${text.slice(0, 9)}…${text.slice(-5)}` : text
}

/** Full UTC timestamp for prose and hover text. */
export function formatTime(value: string) {
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'medium', timeZone: 'UTC' })
    .format(new Date(value)) + ' UTC'
}

/** Compact, sortable UTC instant for aligned table columns: 2026-10-20 06:30:19. */
export function formatInstant(value: string) {
  return new Date(value).toISOString().slice(0, 19).replace('T', ' ')
}

/** A UTC time window; the date is shown once when both ends fall on the same day. */
export function formatWindow(start: string, end: string) {
  const day = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' })
  const clock = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'UTC' })
  const from = new Date(start)
  const to = new Date(end)
  return day.format(from) === day.format(to)
    ? `${day.format(from)}, ${clock.format(from)} to ${clock.format(to)} UTC`
    : `${day.format(from)} ${clock.format(from)} to ${day.format(to)} ${clock.format(to)} UTC`
}

/** Coarse age for lists: now, 5m ago, 3h ago, 2d ago. Future values read as now. */
export function relativeTime(value: string, now = Date.now()) {
  const minutes = Math.max(0, Math.round((now - new Date(value).getTime()) / 60000))
  if (minutes < 1) return 'now'
  if (minutes < 60) return `${minutes}m ago`
  if (minutes < 1440) return `${Math.floor(minutes / 60)}h ago`
  return `${Math.floor(minutes / 1440)}d ago`
}

/** Relative time that also handles the future: in 20m, in 3h. */
export function relativeFromNow(value: string, now = Date.now()) {
  const minutes = Math.round((new Date(value).getTime() - now) / 60000)
  if (minutes <= 0) return relativeTime(value, now)
  if (minutes < 60) return `in ${minutes}m`
  if (minutes < 1440) return `in ${Math.floor(minutes / 60)}h`
  return `in ${Math.floor(minutes / 1440)}d`
}

/** PascalCase API enum to sentence case words: ConfirmedAbuse -> confirmed abuse. */
export function humanize(value: string) {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
}

/** Same as humanize but with a capital first letter, for labels that start a line. */
export function sentence(value: string) {
  const text = humanize(value)
  return text.charAt(0).toUpperCase() + text.slice(1)
}

/** Flattens a JSON object of authoritative fields to `key=value · key=value`. */
export function compactJson(value: string) {
  try {
    const parsed = JSON.parse(value) as Record<string, unknown>
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return value
    return Object.entries(parsed).map(([key, item]) => `${key}=${String(item)}`).join(' · ') || 'No fields'
  } catch {
    return value
  }
}

/** Two-letter operator initials from a display name or subject. */
export function initials(value: string) {
  const words = value.replace(/[^\p{L}\p{N}\s._-]/gu, '').split(/[\s._-]+/).filter(Boolean)
  const letters = words.length >= 2 ? `${words[0]![0]}${words[1]![0]}` : value.slice(0, 2)
  return letters.toUpperCase()
}
