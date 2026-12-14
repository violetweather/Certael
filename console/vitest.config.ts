import { defineConfig } from 'vitest/config'

// Unit tests cover pure logic only (api.ts and src/lib), so they run in Node
// without a browser, a backend, or the Tailwind and React plugins.
export default defineConfig({
  resolve: { alias: { '@': '/src' } },
  test: {
    include: ['src/**/*.test.ts'],
    environment: 'node',
  },
})
