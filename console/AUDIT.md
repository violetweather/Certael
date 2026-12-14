# Console audit

Audit date: 2026-11-14
Target: `Core/console` after the BoardUI redesign
Standard: WCAG 2.2 AA, the console Content-Security-Policy, and the rules in `DESIGN.md`

This replaces the 2026-07-18 audit. Everything below was run or looked at on
2026-11-14 against the production build served by `qa/fixture-server.mjs`
with the BFF's intended security headers. Nothing here was verified against a
real BFF, identity provider or Core.

## Summary

| Area | Result | Evidence |
|---|---|---|
| Accessibility | No serious or critical axe violations | `e2e/smoke.spec.ts`, 11 destinations x 2 themes |
| Keyboard | Search, queue arrows, shortcuts dialog, Escape, drill-in focus return pass | Playwright |
| Restrictive actions | Target, reason, consequence and second confirmation enforced | Playwright |
| Responsive | Inspected at 1440, 1280, 1024 and 390 px in both themes | screenshots, see below |
| CSP | No violations or console errors in any test or capture | `securitypolicyviolation` listener in tests |
| Performance | Initial JS 64.7 kB gzip, down from 132.1 kB | `qa/measure-bundle.mjs` |
| Tests | 39 unit tests, 7 end-to-end tests, all passing | `pnpm run test`, `pnpm run test:e2e` |

## Verified

### Accessibility

- axe-core (tags wcag2a, wcag2aa, wcag21a, wcag21aa, wcag22aa) on Overview,
  Investigations with an open case, Player reports, Economy and
  relationships, Rule packs and profiles, Agent policies and builds,
  Sessions, Audit log, Privacy requests, Versions/tenancy/notifications and
  Case settings, in dark and light: zero serious or critical findings. The
  first run found label-in-name mismatches (WCAG 2.5.3) on the operator menu
  trigger and the overview metric buttons; both were fixed and re-run.
- Colour contrast is part of that scan in both themes; no failures.
- State is never colour alone: case states, lifecycle stages, delivery
  states, binding status and failure counts use an icon and words; graph
  edge kinds differ by dash pattern and are named in a legend.
- Landmarks: primary navigation, investigation queue (`aside`), case
  workspace or view (`main`), case activity (`aside`). Skip links to the
  queue and to main content.
- Loading regions are `role="status"` with `aria-busy`; completed mutations
  announce through the toast region (`aria-live="polite"`, errors as
  `role="alert"`); form errors use `role="alert"` or React Aria's error slot.

### Keyboard and focus

- `/` focuses case search; it is ignored while typing in a field.
- Arrow keys, Home and End move between queue rows; Enter opens a case.
- `?` opens the shortcut list (ignored while typing, which fixes the old
  behaviour of opening it while typing a note); Escape closes dialogs.
- At 390 px, opening a case moves focus to the case workspace and the
  "Case queue" breadcrumb returns focus to the originating row.
- Closing the bounded-action confirmation returns focus to "Review action".
- Every control shows a 2 px cyan focus ring.

### Restrictive actions

- "Review action" stays disabled until target and reason are filled; the
  confirmation is an `alertdialog` that repeats the exact consequence
  ("Ends the current protected session; does not ban the player."), the
  target and the reason, with "Keep reviewing" focused.
- Other restrictive changes (revoke session or build, retire, roll back,
  disable game or environment, stop a binding, delete player data) use a
  reason dialog that shows the exact target and a danger confirm button.
  Player deletion also requires typing the subject twice.
- Permission checks are unchanged: each action renders only with its scope,
  otherwise a message names the missing scope.

### Responsive and themes

Inspected in a browser (Playwright Chromium), screenshots looked at one by
one:

- 1440 x 900, dark and light: all 11 destinations, the case dossier,
  timeline and metadata tabs, relationship graph, tenancy and notifications
  tabs, bounded-action and resolve dialogs, revoke dialog, filter drawer,
  operator menu, shortcuts dialog.
- 1280 x 800, dark: case and economy (website screens).
- 1024 x 768, dark and light: all 11 destinations.
- 390 x 844, dark and light: all 11 destinations, case drill-in.

Problems found and fixed during inspection: filter bars overflowed at
390 px (now a grid), focused content scrolled under the phone top bar (now
`scroll-padding-top`), the dossier fact grid was cramped at 1280 px (now a
container query), table utility classes were overridden by unlayered table
CSS (moved into `@layer components`), timeline timestamps wrapped (now the
compact aligned form), the signal bar list rendered bar before label.

### Content-Security-Policy

Tests and captures listen for `securitypolicyviolation` and console errors
while serving the build with `default-src 'self'; object-src 'none';
frame-ancestors 'none'; base-uri 'self'`. None occurred. The build contains
no inline scripts, no inline `<style>` elements and no `data:` URLs.

## Known gaps

- iOS and iPadOS WebKit only: when a modal opens, React Aria's
  `usePreventScroll` prepends an inline `<style>` with
  `overscroll-behavior: contain`. The CSP blocks it, which logs a violation;
  React Aria still locks page scroll through the CSSOM, and modal bodies set
  `overscroll-behavior: contain` themselves. Not reproduced here (no iOS device).
- The BFF registers its security-header middleware after `UseStaticFiles`,
  so `index.html` and `/assets/*` are served without the CSP and the other
  headers. See the report for the fix; the console was tested as if the
  headers were applied.
- A stored theme that differs from the operating system can show the other
  scheme for one frame on a cold load (no inline script is allowed).
- Screen-reader output was checked through the accessibility tree and axe,
  not with NVDA, JAWS or VoiceOver.
- Not tested against a live BFF or Core; all data came from the fixture
  server.

## Upgrade checks

For the 0.5.0-alpha.1 upgrade, repeat [the console checks](../docs/console-setup.md) with the matching BFF, including sign-in, retained case history and keyboard playback. The audit above covers the original build.
