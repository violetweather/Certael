import { useEffect, useState } from 'react'

/** The value, settled for `delay` ms. Keeps keystrokes from firing a request each. */
export function useDebouncedValue<T>(value: T, delay = 300) {
  const [settled, setSettled] = useState(value)
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(value), delay)
    return () => window.clearTimeout(timer)
  }, [value, delay])
  return settled
}
