# Third-party notices

The operator console includes source code copied from BoardUI and depends on
the open-source packages listed below. Certael itself is licensed under
Apache-2.0 (see the repository root `LICENSE`).

## BoardUI (copied source, MIT)

- Project: https://www.boardui.com/ (source: https://github.com/BoardUI/boardui)
- Licence: MIT. BoardUI's licence page (https://www.boardui.com/license, last
  updated 31 October 2026) states that the free source is published on GitHub
  under the MIT licence and may be used under MIT terms. Only free components
  are used here; no BoardUI Pro components, blocks or templates are included.
- Installed with `npx boardui@latest init --yes` and
  `npx boardui@latest add <component> --yes` (CLI telemetry disabled with
  `BOARDUI_TELEMETRY_DISABLED=1`).

Files that came from BoardUI, all modified for this console (lucide icons
instead of Remix icons, Certael tokens, no gradients or blur, no `next/link`,
no `motion/react`, coarse-pointer 44 px targets):

- `src/components/base/**` (avatar, chip, counter, breadcrumb, button,
  icon button, close button, checkbox, drawer, dropdown, input, label, hint
  text, kbd, modal, notification, number field, pagination, search field,
  segmented control, select, skeleton, spinner, tabs, textarea, toast,
  tooltip)
- `src/components/foundations/**` (direction, chevron icons, scroll fade)
- `src/utils/cx.ts`, `src/utils/directional-icon.ts`,
  `src/utils/use-dismiss-on-outside-press.ts`
- `src/styles/typography.css` (trimmed) and parts of `src/styles/globals.css`
  (table and skeleton styles, button utilities). `src/styles/theme.css` keeps
  BoardUI's token names with Certael values.

```
MIT License

Copyright (c) 2026 Mertcan Dundar Esmergul (BoardUI)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Runtime dependencies (npm)

| Package | Version | Licence | Copyright |
|---|---|---|---|
| react, react-dom | 19.2.7 | MIT | Meta Platforms, Inc. and affiliates |
| react-aria-components | 1.22.1 | Apache-2.0 | Adobe |
| @tanstack/react-query | 5.101.2 | MIT | Tanner Linsley |
| tailwind-merge | 3.7.0 | MIT | Dany Castillo |
| lucide-react | 1.24.0 | ISC | Lucide Icons and Contributors |
| @fontsource-variable/geist, @fontsource-variable/geist-mono | 5.3.0 | SIL OFL 1.1 (fonts), MIT (packaging) | The Geist Project Authors |

## Build and test dependencies (npm, not shipped)

Tailwind CSS and @tailwindcss/vite (MIT), @react-aria/optimize-locales-plugin
(Apache-2.0, Adobe), Vite (MIT), TypeScript (Apache-2.0), Vitest (MIT),
Playwright (Apache-2.0) and @axe-core/playwright (MPL-2.0).
