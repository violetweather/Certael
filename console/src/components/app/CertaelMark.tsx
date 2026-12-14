import { useId } from 'react'

/**
 * The Certael seal: a gradient C with a check inside. The check follows the text colour.
 * Each instance gets its own gradient id, so several marks can share a page even when
 * one of them is hidden with display: none.
 */
export function CertaelMark({ className, label = 'Certael' }: { className?: string; label?: string | null }) {
  const gradient = useId()
  const a11y = label === null ? { 'aria-hidden': true as const } : { role: 'img', 'aria-label': label }
  return <svg {...a11y} viewBox="8 8 48 48" className={className}>
    <defs>
      <linearGradient id={gradient} x1="12" y1="12" x2="52" y2="52" gradientUnits="userSpaceOnUse">
        <stop stopColor="#8b7cff" />
        <stop offset="1" stopColor="#54c8ff" />
      </linearGradient>
    </defs>
    <g fill="none" strokeLinecap="round" strokeLinejoin="round">
      <path d="M46.14 17.86A20 20 0 1 0 46.14 46.14" stroke={`url(#${gradient})`} strokeWidth="6.5" />
      <path d="M22.5 32.5 29 39l12.5-12.5" stroke="currentColor" strokeWidth="5.5" />
    </g>
  </svg>
}
