// Reports raw and gzip sizes of the production build in dist/.
//   initial    = the entry script, its modulepreloads and the stylesheet named in index.html
//   first view = initial + the console shell + the overview view (the default destination)
//   lazy       = every other chunk, fetched when a view, tab or dialog first opens
// Usage: node qa/measure-bundle.mjs [dist]
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { gzipSync } from 'node:zlib'

const dist = process.argv[2] ?? 'dist'
const assets = join(dist, 'assets')
const html = readFileSync(join(dist, 'index.html'), 'utf8')
const files = readdirSync(assets).filter(name => name.endsWith('.js') || name.endsWith('.css'))
const size = name => {
  const body = readFileSync(join(assets, name))
  return { raw: body.length, gzip: gzipSync(body, { level: 9 }).length }
}
const staticImports = name => [...readFileSync(join(assets, name), 'utf8').matchAll(/(?:import|from)\s*["']\.\/([^"']+\.js)["']/g)].map(match => match[1])
const closure = roots => {
  const seen = new Set()
  const visit = name => { if (seen.has(name)) return; seen.add(name); staticImports(name).forEach(visit) }
  roots.forEach(visit)
  return seen
}
const sum = names => [...names].reduce((total, name) => { const s = size(name); return { raw: total.raw + s.raw, gzip: total.gzip + s.gzip } }, { raw: 0, gzip: 0 })
const kb = bytes => `${(bytes / 1000).toFixed(2)} kB`
const line = (label, total) => console.log(`${label.padEnd(34)} ${kb(total.raw).padStart(10)} raw  ${kb(total.gzip).padStart(10)} gzip`)

const entry = [...html.matchAll(/(?:src|href)="\/assets\/([^"]+\.js)"/g)].map(match => match[1])
const css = [...html.matchAll(/href="\/assets\/([^"]+\.css)"/g)].map(match => match[1])
const initial = closure(entry)
const find = prefix => files.find(name => name.startsWith(prefix) && name.endsWith('.js'))
const firstView = closure([...initial, find('ConsoleShell-'), find('OverviewView-')].filter(Boolean))
const allJs = files.filter(name => name.endsWith('.js'))

line('Initial JS (entry + preloads)', sum(initial))
line('Initial CSS', sum(css))
line('First view JS (shell + overview)', sum(firstView))
line(`Lazy JS (${allJs.length - firstView.size} chunks)`, sum(allJs.filter(name => !firstView.has(name))))
line(`All JS (${allJs.length} chunks)`, sum(allJs))
console.log('\nInitial chunks:', [...initial].join(', '))
console.log('\nLargest chunks:')
allJs.map(name => ({ name, ...size(name) })).sort((a, b) => b.gzip - a.gzip).slice(0, 12)
  .forEach(item => console.log(`  ${item.name.padEnd(44)} ${kb(item.raw).padStart(10)} ${kb(item.gzip).padStart(10)}`))
