// Stage U0: capture the production reference site (screenshots, computed styles, tokens, fonts). Zero LLM tokens.
//   node .ai/ui/capture-reference.mjs [--url https://site] [--routes /,/about] [--fonts-out dir] [--css-out dir] [--no-assets]
import fs from 'node:fs';
import path from 'node:path';
import {
  loadConfig, parseArgs, list, routeSlug, ensureDir, abs, writeText, writeJson,
  launchBrowser, newPage, loadAndSettle, extract, screenshot, runInteraction,
} from './lib/common.mjs';
import { stripAstro, prettyCss, analyzeCss, pickFontSource, fontFileName } from './lib/assets.mjs';

const args = parseArgs(process.argv.slice(2));
const cfg = loadConfig();
const base = String(args.url || cfg.referenceUrl || '').replace(/\/+$/, '');
if (!/^https?:\/\//.test(base) || /YOUR-PRODUCTION-SITE/.test(base)) {
  console.error('Set "referenceUrl" in .ai/ui/ui.config.json (or pass --url https://your-site).');
  process.exit(2);
}
const origin = new URL(base).origin;
const refDir = ensureDir(abs(cfg.referenceDir));
const skipExt = /\.(pdf|png|jpe?g|gif|svg|webp|avif|ico|xml|txt|zip|json|css|js|mp4|mp3|woff2?|ttf|otf)$/i;

function normalizeRoute(href) {
  try {
    const u = new URL(href, base + '/');
    if (u.origin !== origin) return null;
    if (skipExt.test(u.pathname)) return null;
    let p = u.pathname || '/';
    if (!p.startsWith('/')) p = '/' + p;
    return p;
  } catch { return null; }
}

async function discoverRoutes(browser) {
  const explicit = list(args.routes);
  if (explicit.length) return explicit;
  if (Array.isArray(cfg.routes)) return cfg.routes;

  const { context, page } = await newPage(browser, cfg.viewports[cfg.viewports.length - 1], cfg);
  const found = new Set(['/']);
  // sitemap(s)
  const seenMaps = new Set();
  const readMap = async (url, depth = 0) => {
    if (seenMaps.has(url) || depth > 2) return;
    seenMaps.add(url);
    try {
      const res = await context.request.get(url, { timeout: 15000 });
      if (!res.ok()) return;
      const xml = await res.text();
      for (const m of xml.matchAll(/<loc>\s*([^<\s]+)\s*<\/loc>/g)) {
        const loc = m[1];
        if (/\.xml(\.gz)?$/i.test(loc)) await readMap(loc, depth + 1);
        else { const r = normalizeRoute(loc); if (r) found.add(r); }
      }
    } catch { /* no sitemap */ }
  };
  for (const s of ['/sitemap-index.xml', '/sitemap.xml', '/sitemap-0.xml']) await readMap(base + s);
  // crawl internal links (BFS)
  const queue = [...found];
  const visited = new Set();
  while (queue.length && visited.size < cfg.maxPages) {
    const r = queue.shift();
    if (visited.has(r)) continue;
    visited.add(r);
    try {
      await page.goto(base + r, { waitUntil: 'load', timeout: 45000 });
      const hrefs = await page.evaluate(() => Array.from(document.querySelectorAll('a[href]')).map((a) => a.href));
      for (const h of hrefs) {
        const n = normalizeRoute(h);
        if (n && !found.has(n)) { found.add(n); queue.push(n); }
      }
    } catch { /* ignore unreachable page */ }
  }
  await context.close();
  let routes = [...found].sort();
  for (const ex of cfg.excludeRoutes || []) { const re = new RegExp(ex); routes = routes.filter((r) => !re.test(r)); }
  return routes.slice(0, cfg.maxPages);
}

async function harvestAssets(browser, route0) {
  const { context, page } = await newPage(browser, cfg.viewports[cfg.viewports.length - 1], cfg);
  await page.goto(base + route0, { waitUntil: 'load', timeout: 60000 });
  const sheets = await page.evaluate(() => ({
    links: Array.from(document.querySelectorAll('link[rel~="stylesheet"]')).map((l) => l.href),
    inline: Array.from(document.querySelectorAll('style')).map((s) => s.textContent || ''),
  }));
  const cssList = [];
  for (const url of sheets.links) {
    try {
      const res = await context.request.get(url, { timeout: 20000 });
      if (res.ok()) cssList.push({ css: await res.text(), url });
    } catch { /* skip */ }
  }
  sheets.inline.forEach((css, i) => cssList.push({ css, url: `${base}${route0}#inline-${i + 1}` }));

  const pretty = cssList.map((c) => ({ ...c, css: prettyCss(stripAstro(c.css)) }));
  writeText(path.join(refDir, 'site.css'), pretty.map((c) => `/* ===== source: ${c.url} ===== */\n${c.css}`).join('\n'));

  const info = analyzeCss(pretty);
  const gen = ensureDir(path.join(refDir, 'generated'));
  const fontsDir = ensureDir(path.join(refDir, 'fonts'));
  const fonts = [];
  const faceCss = [];
  const seen = new Map();
  for (const ff of info.fontFaces) {
    const d = ff.decls;
    const src = pickFontSource(d.src || '', ff.baseUrl.split('#')[0]);
    if (!src) continue;
    const file = fontFileName(src.url);
    if (!seen.has(src.url)) {
      try {
        const res = await context.request.get(src.url, { timeout: 30000 });
        if (!res.ok()) throw new Error(`HTTP ${res.status()}`);
        fs.writeFileSync(path.join(fontsDir, file), await res.body());
        seen.set(src.url, file);
      } catch (e) {
        console.warn(`  ! font download failed: ${src.url} (${e.message})`);
        continue;
      }
    }
    const family = (d['font-family'] || '').trim();
    fonts.push({ family, weight: d['font-weight'] || '400', style: d['font-style'] || 'normal', file, source: src.url });
    const fmt = /\.woff2(\?|$)/i.test(src.url) ? 'woff2' : /\.woff(\?|$)/i.test(src.url) ? 'woff' : /\.ttf(\?|$)/i.test(src.url) ? 'truetype' : 'opentype';
    faceCss.push([
      '@font-face {',
      `  font-family: ${family};`,
      `  font-weight: ${d['font-weight'] || '400'};`,
      `  font-style: ${d['font-style'] || 'normal'};`,
      '  font-display: swap;',
      d['unicode-range'] ? `  unicode-range: ${d['unicode-range']};` : null,
      `  src: url('${cfg.fontUrlPrefix}${file}') format('${fmt}');`,
      '}',
    ].filter(Boolean).join('\n'));
  }
  writeText(path.join(gen, 'fonts.css'), faceCss.join('\n\n') + (faceCss.length ? '\n' : '/* no @font-face rules found */\n'));
  const vars = Object.entries(info.rootVars).map(([k, v]) => `  ${k}: ${v};`).join('\n');
  writeText(path.join(gen, 'tokens.css'), vars ? `:root {\n${vars}\n}\n` : '/* no :root custom properties found; derive tokens from elements.json */\n');
  writeJson(path.join(refDir, 'tokens.json'), {
    referenceUrl: base, capturedAt: new Date().toISOString(),
    rootVars: info.rootVars, breakpoints: info.breakpoints, mediaQueries: info.media, fonts,
  });
  await context.close();

  if (args['fonts-out']) {
    const out = ensureDir(abs(String(args['fonts-out'])));
    for (const f of fs.readdirSync(fontsDir)) fs.copyFileSync(path.join(fontsDir, f), path.join(out, f));
    console.log(`  fonts copied to ${out}`);
  }
  if (args['css-out']) {
    const out = ensureDir(abs(String(args['css-out'])));
    for (const f of ['fonts.css', 'tokens.css']) fs.copyFileSync(path.join(gen, f), path.join(out, f));
    console.log(`  fonts.css + tokens.css copied to ${out}`);
  }
  console.log(`  tokens: ${Object.keys(info.rootVars).length} vars, ${info.breakpoints.length} breakpoints, ${fonts.length} font files`);
}

const browser = await launchBrowser(cfg);
try {
  console.log(`Reference capture: ${base}`);
  const routes = await discoverRoutes(browser);
  console.log(`Routes (${routes.length}): ${routes.join(', ')}`);
  if (!args['no-assets']) await harvestAssets(browser, routes[0] || '/');

  const outline = ['# Reference outline (blocks usable with --scope / -Scope)\n'];
  const manifestRoutes = [];
  for (const route of routes) {
    const slug = routeSlug(route);
    manifestRoutes.push({ path: route, slug });
    ensureDir(path.join(refDir, slug));
    outline.push(`\n## ${route}`);
    for (const vp of cfg.viewports) {
      const { context, page } = await newPage(browser, vp, cfg);
      try {
        await loadAndSettle(page, base + route, cfg);
        const data = await extract(page, cfg, 'ref');
        fs.writeFileSync(path.join(refDir, slug, `${vp.name}.png`), await screenshot(page));
        writeJson(path.join(refDir, slug, `${vp.name}.json`), data);
        outline.push(`\n### ${vp.name} (${vp.width}px) - page height ${data.doc.h}px`);
        for (const b of data.blocks) outline.push(`${b.n}. <${b.tag}> "${b.label}" y=${b.y} h=${b.h}`);
        console.log(`  ${route} @ ${vp.name}: ${data.elements.length} elements, ${data.blocks.length} blocks, height ${data.doc.h}px`);

        for (const it of (cfg.interactions || []).filter((x) => x.route === route && (!x.viewport || x.viewport === vp.name))) {
          await loadAndSettle(page, base + route, cfg);
          const style = await runInteraction(page, it, it.selector);
          if (!style) { console.warn(`  ! interaction "${it.name}" could not run on ${route}`); continue; }
          writeJson(path.join(refDir, slug, `${vp.name}__${it.name}.state.json`), { interaction: it, style });
        }
      } catch (e) {
        console.error(`  ! failed ${route} @ ${vp.name}: ${e.message}`);
      } finally { await context.close(); }
    }
  }
  writeText(path.join(refDir, 'outline.md'), outline.join('\n') + '\n');
  writeJson(path.join(refDir, 'manifest.json'), {
    referenceUrl: base, capturedAt: new Date().toISOString(), browser: browser.version(),
    viewports: cfg.viewports, routes: manifestRoutes,
  });
  console.log(`Reference saved to ${cfg.referenceDir} (see outline.md for block numbers).`);
} finally {
  await browser.close();
}

