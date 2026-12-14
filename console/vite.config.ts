import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import optimizeLocales from '@react-aria/optimize-locales-plugin'

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', '')
  return {
    plugins: [
      // The console UI is English only: keep React Aria's en-US strings and drop the
      // other 33 locales it would otherwise bundle into every overlay and field.
      { ...optimizeLocales.vite({ locales: ['en-US'] }), enforce: 'pre' },
      react(),
      tailwindcss(),
    ],
    resolve: {
      // Root-relative: Vite resolves '/src' from the project root.
      alias: { '@': '/src' },
    },
    server: {
      host: '127.0.0.1',
      port: 4173,
      proxy: {
        '/bff': {
          target: env.CERTAEL_BFF_TARGET ?? 'https://localhost:7184',
          changeOrigin: true,
          secure: false,
        },
      },
    },
    build: {
      sourcemap: mode !== 'production',
      target: 'es2022',
      // The BFF Content-Security-Policy (default-src 'self') blocks data: URLs,
      // so every asset is emitted as a hashed file instead of being inlined.
      assetsInlineLimit: 0,
    },
  }
})
