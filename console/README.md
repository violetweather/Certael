# Certael operator console

For [the 0.4.0-alpha.4 to 0.5.0-alpha.1 upgrade](../docs/platform-upgrade.md), deploy the BFF and console from one revision. Confirm sign-in, case navigation and sign-out against the updated API before admitting operators.

React 19, Vite 8 and TypeScript single-page app for game-security operators.
It is served by `backend/Certael.Console.Bff`, which owns sign-in, the
session cookie, CSRF tokens and every call to Core. The UI is built from
BoardUI components (Tailwind CSS v4 and React Aria); see `DESIGN.md` for the
design system and `THIRD_PARTY_NOTICES.md` for licences.

Use pnpm through corepack (the repo pins pnpm 11.9.0) and Node 22.

```sh
corepack pnpm install
```

## Develop

```sh
corepack pnpm run dev            # http://127.0.0.1:4173, proxies /bff to the BFF
```

The dev server proxies `/bff` to `CERTAEL_BFF_TARGET` (default
`https://localhost:7184`). To work without a backend, run the sample-data
server instead of the BFF:

```sh
CERTAEL_FIXTURE_PORT=7184 corepack pnpm run qa:fixtures
CERTAEL_BFF_TARGET=http://127.0.0.1:7184 corepack pnpm run dev
```

On PowerShell, set the variables with `$env:CERTAEL_FIXTURE_PORT = '7184'`.

## Build

```sh
corepack pnpm run build          # tsc -b, then vite build into dist/
```

`dist/` holds `index.html` and hashed files under `dist/assets/`. The BFF
Docker image copies `dist/` into `wwwroot`; publishing the BFF project
without `-p:BuildConsole=false` runs the same build.

## QA fixtures

`qa/fixture-server.mjs` answers every BFF endpoint the console uses with
sample data (36 cases, findings, sessions, audit events and so on). With
`CERTAEL_FIXTURE_DIST=dist` it also serves the production build and sends the
same security headers the BFF intends, including
`Content-Security-Policy: default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'`.

```sh
corepack pnpm run build
CERTAEL_FIXTURE_PORT=7391 CERTAEL_FIXTURE_DIST=dist corepack pnpm run qa:fixtures
# open http://127.0.0.1:7391
```

Other QA scripts:

- `node qa/screenshots.mjs <base-url> <output-dir> [before|after|website]`
  captures the review screenshots (1440 x 900 and 390 x 844, both themes) or
  the two 1280 x 800 screens used on the public website.
- `node qa/measure-bundle.mjs` reports raw and gzip sizes of the initial,
  first-view and lazy JavaScript in `dist/`.

## Tests

```sh
corepack pnpm run test           # Vitest unit tests, Node only
corepack pnpm run test:e2e       # builds, then Playwright smoke tests
```

- Unit tests (`src/**/*.test.ts`) cover the request, query and CSRF handling
  in `src/api.ts` with a stubbed `fetch`, plus the pure helpers in `src/lib`.
- End-to-end tests (`e2e/`) build the app, start the fixture server on port
  7392 and check that the queue loads, a case opens, every navigation
  destination renders, keyboard shortcuts work, the theme toggle persists,
  restrictive actions need a second confirmation, narrow drill-in restores
  focus, and axe finds no serious or critical WCAG 2.2 AA violations in
  either theme. Any console error or CSP violation fails a test.

Playwright needs a browser once per machine:
`corepack pnpm exec playwright install chromium`.

## Layout

```
src/
  main.tsx, App.tsx      entry: theme, session check, lazy console shell
  api.ts                 BFF contract (endpoints, types, CSRF)
  shell/                 navigation rail, phone drawer, shortcuts, queue state
  views/<area>/          one lazily loaded module per destination
  components/base/       BoardUI components (copied source, adapted)
  components/app/        console building blocks: tables, panels, dialogs, states
  lib/                   pure helpers with unit tests
  hooks/                 small React hooks
  styles/                theme tokens, typography, global styles
```
