import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@fontsource-variable/geist'
import '@fontsource-variable/geist-mono'
import './styles/globals.css'
import { applyTheme } from './lib/theme'
import { App } from './App'

// Apply the stored theme before the first render so the page never flashes
// the other scheme. (An inline script in index.html would be faster, but the
// Content-Security-Policy does not allow inline scripts.)
applyTheme()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
