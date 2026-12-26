import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

const destinations = [
  { nav: 'Overview', heading: 'Overview' },
  { nav: 'Investigations', heading: 'Cases' },
  { nav: 'Player reports', heading: 'Player reports' },
  { nav: 'Economy and relationships', heading: 'Economy and relationships' },
  { nav: 'Rule packs and profiles', heading: 'Rule packs and profiles' },
  { nav: 'Agent policies and builds', heading: 'Agent policies and builds' },
  { nav: 'Sessions', heading: 'Sessions' },
  { nav: 'Audit log', heading: 'Audit log' },
  { nav: 'Privacy requests', heading: 'Privacy requests' },
  { nav: 'Versions, tenancy, and notifications', heading: 'Versions, tenancy, and notifications' },
  { nav: 'Case settings', heading: 'Case settings' },
]

/** Fails the test on page errors, console errors, or any Content-Security-Policy violation. */
async function watch(page: Page) {
  const problems: string[] = []
  page.on('pageerror', error => problems.push(`pageerror: ${error.message}`))
  page.on('console', message => { if (message.type() === 'error') problems.push(`console: ${message.text()}`) })
  await page.addInitScript(() => {
    document.addEventListener('securitypolicyviolation', event => {
      console.error(`CSP violation: ${event.violatedDirective} ${event.blockedURI}`)
    })
  })
  return problems
}

async function go(page: Page, nav: string) {
  await page.getByRole('navigation', { name: 'Primary navigation' }).getByRole('button', { name: nav, exact: true }).click()
}

async function axe(page: Page) {
  const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze()
  return results.violations
    .filter(violation => violation.impact === 'serious' || violation.impact === 'critical')
    .map(violation => `${violation.id} (${violation.impact}): ${violation.nodes.slice(0, 3).map(node => node.target.join(' ')).join(' | ')}`)
}

test('the case queue loads and a case opens', async ({ page }) => {
  const problems = await watch(page)
  await page.goto('/')
  await go(page, 'Investigations')
  const queue = page.getByRole('complementary', { name: 'Investigation queue' })
  await expect(queue.getByRole('list', { name: '25 cases' })).toBeVisible()
  await queue.getByRole('button', { name: /Impossible progression sequence/ }).first().click()
  const workspace = page.getByRole('main', { name: 'Case workspace' })
  await expect(workspace.getByRole('heading', { level: 1, name: 'Impossible progression sequence' })).toBeVisible()
  await expect(workspace.getByRole('tab', { name: /Evidence/ })).toBeVisible()
  await expect(workspace.getByRole('table')).toContainText('circular-transfer')
  await workspace.getByRole('tab', { name: /Timeline/ }).click()
  await expect(workspace.getByRole('heading', { name: 'Reconstruct the sequence' })).toBeVisible()
  const replay = workspace.getByRole('group', { name: 'Evidence replay' })
  await expect(replay).toContainText('Event 1 of 4')
  await replay.getByRole('button', { name: 'Next event' }).click()
  await expect(replay).toContainText('reward-velocity')
  await replay.getByRole('button', { name: 'Bookmark event' }).click()
  await replay.getByRole('button', { name: 'Previous event' }).click()
  await replay.getByRole('button', { name: 'Go to event 2' }).click()
  await expect(replay.getByRole('slider')).toHaveValue('2')
  await replay.getByRole('button', { name: 'Play events' }).click()
  await expect(replay.getByRole('slider')).toHaveValue('3')
  await replay.getByRole('button', { name: 'Pause' }).click()
  await expect(replay).toContainText('circular-transfer')
  await queue.getByRole('button', { name: 'Next' }).click()
  await expect(queue.getByRole('list', { name: '11 cases' })).toBeVisible()
  expect(problems).toEqual([])
})

test('every navigation destination renders', async ({ page }) => {
  const problems = await watch(page)
  await page.goto('/')
  for (const destination of destinations) {
    await go(page, destination.nav)
    await expect(page.getByRole('heading', { level: 1, name: destination.heading })).toBeVisible()
    await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
  }
  expect(problems).toEqual([])
})

test('keyboard: slash focuses search, arrows move through the queue, question mark lists shortcuts', async ({ page }) => {
  await page.goto('/')
  await go(page, 'Investigations')
  await expect(page.getByRole('list', { name: '25 cases' })).toBeVisible()
  await page.keyboard.press('/')
  await expect(page.getByRole('searchbox', { name: 'Search cases' })).toBeFocused()
  const rows = page.getByRole('list', { name: '25 cases' }).getByRole('button')
  await rows.first().focus()
  await page.keyboard.press('ArrowDown')
  await expect(rows.nth(1)).toBeFocused()
  await page.keyboard.press('?')
  await expect(page.getByRole('dialog', { name: 'Keyboard shortcuts' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
})

test('the theme toggle switches scheme and persists', async ({ page }) => {
  await page.goto('/')
  const html = page.locator('html')
  const background = () => page.evaluate(() => getComputedStyle(document.body).backgroundColor)
  const dark = await background()
  await page.getByRole('button', { name: 'Switch to light theme' }).click()
  await expect(html).toHaveClass(/\blight\b/)
  expect(await background()).not.toBe(dark)
  await page.reload()
  await expect(html).toHaveClass(/\blight\b/)
  await expect(page.getByRole('button', { name: 'Switch to dark theme' })).toBeVisible()
  await page.getByRole('button', { name: 'Switch to dark theme' }).click()
  await expect(html).toHaveClass(/\bdark\b/)
  expect(await background()).toBe(dark)
})

test('restrictive actions require a target, a reason and a second confirmation', async ({ page }) => {
  await page.goto('/?case=00000000-0000-4000-8000-000000000001')
  const panel = page.getByRole('complementary', { name: 'Case activity and bounded actions' })
  const review = panel.getByRole('button', { name: 'Review action' })
  await expect(review).toBeDisabled()
  await panel.getByRole('textbox', { name: 'Target identifier' }).fill('session-123')
  await panel.getByRole('textbox', { name: 'Required reason' }).fill('Confirmed replay of reward redemption.')
  await review.click()
  const dialog = page.getByRole('alertdialog')
  await expect(dialog).toContainText('Ends the current protected session; does not ban the player.')
  await expect(dialog).toContainText('session-123')
  await dialog.getByRole('button', { name: 'Keep reviewing' }).click()
  await expect(page.getByRole('alertdialog')).toHaveCount(0)
  await expect(review).toBeFocused()
})

test.describe('narrow layout', () => {
  test.use({ viewport: { width: 390, height: 844 } })
  test('drill-in moves focus into the case and back to the row', async ({ page }) => {
    await page.goto('/')
    await page.getByRole('button', { name: 'Open navigation' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Investigations', exact: true }).click()
    const row = page.getByRole('button', { name: /Repeated authoritative reward redemption/ }).first()
    await row.click()
    await expect(page.getByRole('main', { name: 'Case workspace' })).toBeFocused()
    await page.getByRole('navigation', { name: 'Case location' }).getByRole('button', { name: 'Case queue' }).click()
    await expect(row).toBeFocused()
  })
})

test('axe finds no serious or critical violations on the main views', async ({ page }) => {
  test.setTimeout(90_000)
  const found: string[] = []
  for (const scheme of ['dark', 'light'] as const) {
    await page.emulateMedia({ colorScheme: scheme })
    await page.goto('/')
    for (const destination of destinations) {
      await go(page, destination.nav)
      await expect(page.getByRole('heading', { level: 1, name: destination.heading })).toBeVisible()
      await expect(page.locator('[aria-busy="true"]')).toHaveCount(0)
      if (destination.nav === 'Investigations') await expect(page.getByRole('tab', { name: /Dossier/ })).toBeVisible()
      found.push(...(await axe(page)).map(item => `${scheme} ${destination.nav}: ${item}`))
    }
  }
  expect(found).toEqual([])
})

test('operator can review an offline rule comparison without publishing', async ({ page }) => {
  const problems = await watch(page)
  await page.goto('/')
  await go(page, 'Economy and relationships')
  await page.getByRole('tab', { name: 'Rule comparison' }).click()
  const counts = { compared: 2, baseline: 1, candidate: 2, added: 1, removed: 0, unresolved: 0 }
  const sample = { tenant: 'qa-tenant', environment: 'staging', game: 'arena', pack: 'rules', schema: 'certael.trial.v1',
    baseline: 'a'.repeat(64), candidate: 'b'.repeat(64), groups: { legitimate: counts, abuse: counts, unknown: counts } }
  const picker = page.getByLabel('Comparison summary')
  await picker.setInputFiles({ name: 'trial.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(sample)) })
  await expect(page.getByText(/Hold rollout/)).toBeVisible()
  await expect(page.getByRole('rowheader', { name: 'legitimate' })).toBeVisible()
  expect(await axe(page)).toEqual([])
  await picker.setInputFiles({ name: 'wrong.json', mimeType: 'application/json', buffer: Buffer.from('{}') })
  await expect(page.getByText(/Choose a valid summary/)).toBeVisible()
  await expect(page.getByText(/Hold rollout/)).toHaveCount(0)
  expect(problems).toEqual([])
})
