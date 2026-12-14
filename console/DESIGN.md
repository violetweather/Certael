---
name: Certael Operator Console
description: A precise, calm, forensic workspace for explainable game-security decisions.
foundation: BoardUI free components (React 19, Tailwind CSS v4, React Aria), copied into src/components/base
themes: dark (designed default) and light, one token list using light-dark()
colors:
  background-full: "light #f9fafb · dark oklch(14.5% 0.008 275)"
  background-chrome: "light oklch(96.6% 0.003 275) · dark oklch(12.8% 0.007 275)"
  background-primary-default: "light #ffffff · dark oklch(17.8% 0.009 275)"
  background-selected: "light oklch(95.5% 0.025 200) · dark oklch(23% 0.03 200)"
  separator-border: "light oklch(90% 0.005 275) · dark oklch(28.5% 0.012 275)"
  border-button-default: "light oklch(62% 0.012 275) · dark oklch(47% 0.014 275)"
  text-primary: "light oklch(21% 0.01 275) · dark oklch(95.5% 0.005 275)"
  text-secondary: "light oklch(42% 0.014 275) · dark oklch(79% 0.012 275)"
  text-tertiary: "light oklch(50% 0.014 275) · dark oklch(70% 0.014 275)"
  accent-600: "light oklch(48% 0.085 200) · dark #58c7c8 (Verified Cyan)"
  status-confirmed: "light oklch(46% 0.1 155) · dark #75c99b"
  status-review: "light oklch(50% 0.105 75) · dark #d7af62"
  status-restriction: "light oklch(50% 0.16 22) · dark #e48b8f"
  status-context: "light oklch(48% 0.13 255) · dark #79aee8"
typography:
  family: "Geist Variable (sans), Geist Mono Variable (machine values), self-hosted"
  title-1: "24/34 regular, page titles"
  title-2: "20/26, case title and queue heading"
  title-3: "18/26 medium, finding heading"
  headline: "16/22, prose and panel headings"
  body: "14/20, controls, table cells, labels"
  caption-1: "12/16, eyebrows, metadata, table headers"
rounded:
  micro: "4px (radius-sm)"
  control: "6px (radius-2lg, radius-md, radius-lg)"
  overlay: "8px (radius-xl, radius-2xl, radius-3xl)"
breakpoints:
  phone: "below 640px: top bar and navigation drawer"
  drill-in: "below 960px: queue and case are separate screens"
  activity-pane: "from 1280px: case activity and bounded action sit beside the dossier"
---

# Design system: Certael operator console

## Overview

**Creative north star: "The forensic workbench."** The console is a dense,
quiet tool for people who read evidence under time pressure. It has a
persistent navigation rail, master-detail queues, dossier panels, evidence
tables and activity timelines, and every view uses the same few parts.

The UI is built on the free BoardUI components. Their source lives in
`src/components/base` and `src/components/foundations` and was adapted to
this product: lucide icons instead of Remix icons, Certael tokens instead of
BoardUI's blue palette, flat fills instead of gradients, no blur, no
`motion/react`, and 44 px targets on touch screens. Pro blocks are not used.
See `THIRD_PARTY_NOTICES.md`.

**Key characteristics**

- Graphite neutrals (hue 275) shared with the public website. Dark is the
  designed theme; light uses the same tokens. Without a stored choice the
  console follows the operating system.
- One interaction accent, Verified Cyan, for focus, selection, primary
  actions and verified links.
- Four status colours, always paired with an icon and a word.
- Divided panels on a flat page; one diffuse shadow only on overlays.
- Geist for interface text, Geist Mono only for machine values.

## Tokens and themes

`src/styles/theme.css` keeps BoardUI's semantic token names
(`text-text-primary`, `bg-background-primary-default`,
`border-border-button-default`, `ring-border-focus-ring` and so on) and fills
each with one `light-dark(light, dark)` value. There is one token list, not a
light block and a dark block.

The scheme comes from `color-scheme` on `<html>`:

- no class: follows `prefers-color-scheme`;
- `.dark` or `.light`: a manual choice, stored in `localStorage` under
  `certael.theme`.

The rail has a one-press theme toggle (sun or moon icon). The operator menu
and the phone navigation drawer offer "Match system", "Dark" and "Light".
`src/lib/theme.ts` applies the class before the first render. Because the
Content-Security-Policy forbids inline scripts, the class is applied by the
entry module rather than a script in `index.html`, so a stored choice that
differs from the operating system can show the other scheme for one frame
on a cold load.

Lightning CSS (inside Tailwind) compiles `light-dark()` into a variable-based
fallback for older Safari; no runtime code is involved.

## Colour

Surfaces get lighter as they come forward: page (`background-full`), chrome
(rail, page headers, tab strips), panel (`background-primary-default`),
hover, selected. Separators are structural only; the control edge
(`border-button-default`) keeps a 3:1 boundary for fields and buttons in both
schemes.

Verified Cyan (`accent-600`) marks focus rings, the current navigation item,
the selected case row, the active tab underline, primary buttons, rule links
and chart bars. It never decorates passive content. In light mode it darkens
to `oklch(48% 0.085 200)` so text and white-on-cyan buttons pass AA.

Status colours (`status-confirmed`, `status-review`, `status-restriction`,
`status-context`) appear only inside chips, callouts and chart legends.
`StateBadge` and `StageBadge` (`src/components/app/StatusChip.tsx`) give
every tone its own icon (check, clock, cross, dot, minus) next to the label,
so state never depends on colour.

Measured contrast (axe, both themes, every main view): no AA failures.

## Typography

Geist carries all hierarchy; the BoardUI type ramp (`src/styles/typography.css`)
is trimmed to title 1 to 3, headline, body, body 2 and caption sizes.

- Prose (finding summaries, notes, page descriptions) uses headline, 16 px.
- Controls, labels and table cells use body, 14 px.
- Eyebrows, table headers and metadata use caption, 12 px.
- Geist Mono (`machine` utility) is only for IDs, digests, versions, rule IDs
  and aligned timestamps. Aligned time columns use `2026-10-20 06:30:19` with
  the full UTC timestamp on hover.

## Layout

- From 640 px: a 56 px icon rail with tooltips, the view, and a shortcut
  footer. Below 640 px: a sticky top bar with the current destination, the
  theme toggle and a menu button that opens a navigation drawer.
- Investigations is master-detail from 960 px (320 px queue). Below that,
  choosing a case drills in, moves focus to the case, and the "Case queue"
  breadcrumb returns focus to the originating row.
- From 1280 px the case activity and bounded action panel sit in a right
  column; below, the bounded action panel follows the dossier.
- The dossier switches between one and two columns with a container query,
  so it adapts to the space left by the queue and activity column.
- Operations views share `Workspace` (page header on the chrome surface),
  `FilterBar` (fields that apply together) and `Section` (bordered panel).

## Components

| Need | Component |
|---|---|
| Actions | BoardUI `Button` (primary, secondary, ghost, danger), `IconButton`, `CloseButton` |
| Fields | `Input`, `Textarea` (with counter), `Select`, `NumberField`, `Checkbox`, `SearchField` |
| Navigation | `Tabs`, `SegmentedControl` (queue state), `Breadcrumb`, `Pagination`, `Dropdown` (operator menu), `Drawer` (phone navigation, queue filters) |
| Overlays | `Modal` for every reason and confirmation dialog, `Tooltip` on the rail |
| Status | `Chip` (status tones), `Counter` (tab and filter counts), `Kbd`, `Avatar` |
| Feedback | `Skeleton` for loading, `Toast` for completed mutations (polite live region; errors announce as alerts), `Spinner` in pending search |
| Tables | BoardUI table styles (`.bui-table`) on native `<table>` markup in `DataTable` |

Tables stay native HTML rather than React Aria's grid so Tab reaches row
buttons in reading order and headers stay semantic. Long client-side lists
(case evidence, edges, notifications) paginate 25 rows at a time; server
lists use cursor pages; activity and timelines show more on request.

Buttons are 36 px on fine pointers and 44 px on coarse pointers
(`pointer-coarse:`). Fields show a 1 px control edge at rest and a 2 px
cyan ring on focus; errors appear below the field through React Aria's
error slot.

## Bounded and restrictive actions

Every administrative change goes through `ReasonDialog`: a required audit
reason, the exact target, and for restrictive changes an `alertdialog` with a
danger confirm button. Bounded case actions keep four steps: the case must be
in review, the delegated `cases:act` scope is checked, the form names the
action, target and reason beside the exact consequence text, and a second
dialog repeats consequence, target and reason before "Approve". Player data
deletion also requires typing the subject twice.

## Loading, empty and error states

- Loading: skeletons shaped like the content (queue rows, tables, dossier,
  whole views), marked `aria-busy` with a status label.
- Empty: `InlineEmpty` says what is missing and what changes it.
- Errors: `PageStatus` with "Try again"; 403 answers explain which scope is
  missing; 409 answers ask the operator to refresh.

## Performance rules

- The entry chunk checks the session and renders the loading state. The
  console shell starts downloading in parallel with the session request.
- Each destination, secondary case tab, dialog body, the queue filter drawer,
  the phone navigation drawer and the relationship graph is a lazy chunk.
  Dialog chunks preload on hover or focus of their trigger.
- TanStack Query: 30 s stale time, no refetch on window focus, no retry on
  4xx. Only the overview (every 60 s, as its copy says) and notification
  deliveries (every 60 s) poll, and only while the tab is visible.
- Queue search waits 300 ms after typing; other filters apply on "Apply".
- React Aria locale strings are limited to en-US at build time.

## Content Security Policy

The console must run under `default-src 'self'; object-src 'none';
frame-ancestors 'none'; base-uri 'self'`. So: no inline scripts or `<style>`
elements, no `data:` assets (`assetsInlineLimit: 0`), no remote fonts or CDNs,
no `eval`. React sets `style` props through the CSSOM, which the policy
allows. React Aria's pressable `touch-action` rule ships in `globals.css`;
`index.html` carries an element with id `react-aria-pressable-style` so React
Aria does not try to inject it.

## Do and don't

**Do**

- Keep evidence, rule versions, timestamps and activity visibly connected.
- Pair every status colour with an icon and words.
- Name the exact consequence before a restrictive action can proceed.
- Use the existing token names; add a token rather than a raw colour.

**Don't**

- Use gradients, blur, glass, glow, or neon "SOC wall" styling.
- Nest panels inside panels or arrange the product as a card grid.
- Show unexplained risk graphics or fake metrics.
- Add `dark:` colour variants; tokens already switch.
- Add inline scripts or styles, remote assets, or a second icon family.

## Upgrade checks

In the 0.5.0-alpha.1 case timeline, keep activity timestamps, event position and playback controls readable on a narrow screen. Check focus after each navigation step.
