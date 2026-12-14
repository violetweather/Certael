// Captures console screenshots against a running fixture server.
// Usage: node qa/screenshots.mjs <base-url> <output-dir> [set]
//   set = before | after | website  (default: after)
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'
import { chromium } from '@playwright/test'

const [baseUrl = 'http://127.0.0.1:7391', outDir = 'qa-screens', set = 'after'] = process.argv.slice(2)
await mkdir(outDir, { recursive: true })
const browser = await chromium.launch()

async function open(viewport, theme) {
  const context = await browser.newContext({ viewport, colorScheme: theme ?? 'dark', reducedMotion: 'reduce' })
  if (theme) await context.addInitScript(value => localStorage.setItem('certael.theme', value), theme)
  const page = await context.newPage()
  page.on('pageerror', error => console.error('pageerror', error.message))
  page.on('console', message => { if (message.type() === 'error') console.error('console', message.text()) })
  return page
}
async function settle(page) {
  await page.waitForLoadState('networkidle')
  await page.evaluate(() => document.fonts.ready)
  await page.waitForTimeout(700)
}
async function nav(page, label) {
  // Phones (the redesigned console) put navigation in a drawer behind a menu button.
  const menu = page.getByRole('button', { name: 'Open navigation' })
  if (await menu.isVisible().catch(() => false)) {
    await menu.click()
    await page.getByRole('dialog').getByRole('button', { name: label, exact: true }).click()
  } else {
    await page.getByRole('navigation', { name: 'Primary navigation' }).getByRole('button', { name: label, exact: true }).first().click()
  }
  await settle(page)
}
async function shot(page, name) {
  await page.screenshot({ path: join(outDir, `${name}.png`) })
  console.log('saved', name)
}

const desktop = { width: 1440, height: 900 }
const phone = { width: 390, height: 844 }

if (set === 'website') {
  const page = await open({ width: 1280, height: 800 }, 'dark')
  await page.goto(`${baseUrl}/?case=00000000-0000-4000-8000-000000000001`); await settle(page)
  await shot(page, 'console-case')
  await nav(page, 'Economy and relationships')
  await shot(page, 'console-economy')
  await browser.close(); process.exit(0)
}

const themes = set === 'before' ? [undefined] : ['dark', 'light']
for (const theme of themes) {
  const suffix = theme && theme !== 'dark' ? `-${theme}` : ''
  const page = await open(desktop, theme)
  await page.goto(baseUrl); await settle(page)
  if (!suffix) await shot(page, '1440-overview')
  await nav(page, 'Investigations')
  await shot(page, `1440-queue${suffix}`)
  await page.getByRole('button', { name: /Repeated authoritative reward redemption/ }).first().click()
  await settle(page)
  await shot(page, `1440-case${suffix}`)
  if (!suffix) {
    await nav(page, 'Economy and relationships'); await shot(page, '1440-economy')
    await nav(page, 'Rule packs and profiles'); await shot(page, '1440-configurations')
    await nav(page, 'Audit log'); await shot(page, '1440-audit')
  }
  await page.context().close()

  const mobile = await open(phone, theme)
  await mobile.goto(baseUrl); await settle(mobile)
  await nav(mobile, 'Investigations')
  await shot(mobile, `390-queue${suffix}`)
  await mobile.getByRole('button', { name: /Repeated authoritative reward redemption/ }).first().click()
  await settle(mobile)
  await shot(mobile, `390-case${suffix}`)
  await mobile.context().close()
}
await browser.close()
