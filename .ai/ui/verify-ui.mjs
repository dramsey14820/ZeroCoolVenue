// Stage U3 visual gate: render the app, diff against the captured reference, write a concise text report.
//   node .ai/ui/verify-ui.mjs [--route /about] [--scope 2,3] [--lock] [--no-start] [--no-axe] [--report .ai/last-ui-diff.txt]
// Exit codes: 0 = within tolerance, 1 = differences found, 2 = tool/setup error.
import fs from 'node:fs';
import path from 'node:path';
import { spawn, execSync } from 'node:child_process';
import {
  loadConfig, parseArgs, list, routeSlug, ensureDir, abs, writeText, writeJson, readJsonFile,
  launchBrowser, newPage, loadAndSettle, extract, screenshot, runInteraction,
} from './lib/common.mjs';
import { compareElements, compareState } from './lib/compare.mjs';
import { diffImages, writeCrop, encode } from './lib/pixels.mjs';

const args = parseArgs(process.argv.slice(2));
const cfg = loadConfig();
const refDir = abs(cfg.referenceDir);
const outDir = ensureDir(abs(cfg.outDir));
const reportPath = abs(typeof args.report === 'string' ? args.report : '.ai/last-ui-diff.txt');
const lockPath = abs('.ai/ui/locked/locked.json');
const tol = cfg.tolerance;
const scopeBlocks = list(args.scope).map(Number).filter(Number.isFinite);
const appBase = cfg.appUrl.replace(/\/+$/, '');

function fail(msg) {
  console.error(`UI VERIFY ERROR: ${msg}`);
  writeText(reportPath, `\ufeff=== UI DIFF REPORT ===\nRESULT: ERROR\n${msg}\n`);
  process.exit(2);
}

async function isUp(url) {
  try {
    const r = await fetch(url, { signal: AbortSignal.timeout(3000) });
    return r.status < 500;
  } catch { return false; }
}

async function ensureApp() {
  const ready = appBase + (cfg.app.readyPath || '/');
  const up = await isUp(ready);
  if (up && (args['no-start'] || !cfg.app.start || cfg.app.reuseRunning)) return { stop() {} };
  if (up) fail(`Something is already serving ${ready}. Stop it (it may hold stale code), or set app.reuseRunning=true in ui.config.json / pass --no-start.`);
  if (args['no-start'] || !cfg.app.start) fail(`App is not reachable at ${ready} and no app.start command is configured.`);
  const tail = [];
  const child = spawn(cfg.app.start, { shell: true, cwd: abs(cfg.app.cwd || '.'), stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });
  const keep = (d) => { for (const l of String(d).split(/\r?\n/)) if (l.trim()) { tail.push(l); if (tail.length > 40) tail.shift(); } };
  child.stdout.on('data', keep);
  child.stderr.on('data', keep);
  let exited = false;
  child.on('exit', () => { exited = true; });
  const stop = () => {
    try {
      if (process.platform === 'win32') execSync(`taskkill /pid ${child.pid} /T /F`, { stdio: 'ignore' });
      else child.kill('SIGTERM');
    } catch { /* already gone */ }
  };
  const deadline = Date.now() + (cfg.app.timeoutSec || 180) * 1000;
  while (Date.now() < deadline) {
    if (await isUp(ready)) return { stop };
    if (exited) { fail(`App process exited before becoming ready. Last output:\n${tail.slice(-15).join('\n')}`); }
    await new Promise((r) => setTimeout(r, 1000));
  }
  stop();
  fail(`App did not become ready at ${ready} within ${cfg.app.timeoutSec}s. Last output:\n${tail.slice(-15).join('\n')}`);
}

if (!fs.existsSync(path.join(refDir, 'manifest.json'))) fail(`No reference capture found in ${cfg.referenceDir}. Run capture-reference first.`);
const manifest = readJsonFile(path.join(refDir, 'manifest.json'));
const wantRoutes = list(args.route);
const routes = manifest.routes.filter((r) => !wantRoutes.length || wantRoutes.includes(r.path));
if (!routes.length) fail(`None of the requested routes exist in the reference (${manifest.routes.map((r) => r.path).join(', ')}).`);
const locked = fs.existsSync(lockPath) ? readJsonFile(lockPath) : {};

const app = await ensureApp();
const browser = await launchBrowser(cfg);

const items = new Map();        // merged divergences
const missingItems = new Map();
const bandLines = [];
const stateLines = [];
const advisory = new Set();
const lockUpdates = {};
let rawLines = 0;
let rawMissing = 0;
let bandsOver = 0;
let bandPctSum = 0;
let heightFails = 0;
let regressions = 0;
let cropCount = 0;
let loadErrors = 0;
const axeSeen = new Set();

try {
  for (const route of routes) {
    for (const vp of cfg.viewports) {
      const refFile = path.join(refDir, route.slug, `${vp.name}.json`);
      if (!fs.existsSync(refFile)) continue;
      const ref = readJsonFile(refFile);
      const refPng = fs.readFileSync(path.join(refDir, route.slug, `${vp.name}.png`));
      const appPath = cfg.routeMap[route.path] || route.path;
      const url = appBase + appPath;
      const { context, page, runtime } = await newPage(browser, vp, cfg, { collectRuntime: true });
      try {
        try { await loadAndSettle(page, url, cfg); } catch (e) {
          loadErrors++;
          items.set(`${route.path}|load|${vp.name}`, { route: route.path, vps: new Set([vp.name]), tag: 'page', ident: url, lines: [`ERROR: could not load page: ${String(e.message).split('\n')[0]}`], regression: false });
          rawLines += 50;
          continue;
        }
        const data = await extract(page, cfg, 'app');
        const appPng = await screenshot(page);
        fs.writeFileSync(path.join(ensureDir(path.join(outDir, 'app')), `${route.slug}-${vp.name}.png`), appPng);
        const lockKey = `${route.path}|${vp.name}`;
        const cmp = compareElements(ref, data, { tol, scopeBlocks, locked: new Set(locked[lockKey] || []) });

        // pixel diff + bands
        const px = diffImages(refPng, appPng, { pixelThreshold: tol.pixelThreshold, bandHeight: cfg.report.bandHeight });
        fs.writeFileSync(path.join(ensureDir(path.join(outDir, 'diff')), `${route.slug}-${vp.name}.png`), encode(px.diff));
        const considered = px.bands.filter((b) => !cmp.scopeRanges.length || cmp.scopeRanges.some((r) => b.y0 < r.y + r.h && b.y1 > r.y));
        for (const b of considered) {
          bandPctSum += b.percent;
          if (tol.pixelGate && b.percent > tol.bandPercent) {
            bandsOver++;
            bandLines.push(`[${route.path} @ ${vp.name}] pixel diff y=${b.y0}-${b.y1}: ${b.percent.toFixed(1)}% (limit ${tol.bandPercent}%)`);
          }
        }
        if (!cmp.scopeRanges.length && Math.abs(px.refSize.h - px.appSize.h) > tol.pageHeight) {
          heightFails++;
          bandLines.push(`[${route.path} @ ${vp.name}] page height: expected ${px.refSize.h}px, actual ${px.appSize.h}px`);
        }

        for (const d of cmp.divergences) {
          rawLines += d.lines.length;
          if (d.regression) regressions++;
          const key = `${route.path}|${d.id}|${d.lines.join('\n')}`;
          const prev = items.get(key);
          if (prev) prev.vps.add(vp.name);
          else items.set(key, { route: route.path, vps: new Set([vp.name]), tag: d.tag, ident: d.ident, lines: d.lines, regression: d.regression, refY: d.refY });
          if (cropCount < cfg.report.crops && d.box && !prev) {
            cropCount++;
            writeCrop(path.join(outDir, 'crops', `${cropCount}-${route.slug}-${vp.name}.png`), px, d.box);
          }
        }
        for (const m of cmp.missing) {
          rawMissing++;
          const key = `${route.path}|${m.id}`;
          const prev = missingItems.get(key);
          if (prev) prev.vps.add(vp.name);
          else missingItems.set(key, { route: route.path, vps: new Set([vp.name]), tag: m.tag, ident: m.ident });
        }
        lockUpdates[lockKey] = cmp.pairedClean;

        // interactions (hover/focus/click states)
        for (const it of (cfg.interactions || []).filter((x) => x.route === route.path && (!x.viewport || x.viewport === vp.name))) {
          const sf = path.join(refDir, route.slug, `${vp.name}__${it.name}.state.json`);
          if (!fs.existsSync(sf)) continue;
          await loadAndSettle(page, url, cfg);
          const style = await runInteraction(page, it, it.appSelector || it.selector);
          const refState = readJsonFile(sf).style;
          if (!style) { stateLines.push(`[${route.path} @ ${vp.name}] state "${it.name}": element not found/interactable in app (${it.appSelector || it.selector})`); rawLines++; continue; }
          for (const l of compareState(refState, style, tol)) { stateLines.push(`[${route.path} @ ${vp.name}] state "${it.name}" ${l}`); rawLines++; }
        }

        // advisory: accessibility + runtime errors
        if (cfg.axe.enabled && !args['no-axe']) {
          try {
            const { AxeBuilder } = await import('@axe-core/playwright');
            const res = await new AxeBuilder({ page }).analyze();
            for (const v of res.violations.filter((x) => x.impact === 'serious' || x.impact === 'critical')) {
              const k = `${route.path}|${v.id}`;
              if (axeSeen.has(k)) continue;
              axeSeen.add(k);
              advisory.add(`A11Y [${v.impact}] ${route.path}: ${v.id} (${v.nodes.length} nodes) e.g. ${String((v.nodes[0] || {}).target || '').slice(0, 80)}`);
            }
          } catch { /* axe optional */ }
        }
        for (const r of [...new Set(runtime)].slice(0, 5)) advisory.add(`RUNTIME ${route.path} @ ${vp.name}: ${r}`);
      } finally {
        await context.close();
      }
    }
  }
} finally {
  await browser.close();
  app.stop();
}

const divergenceCount = items.size;
const missingCount = missingItems.size;
const pass = divergenceCount === 0 && missingCount === 0 && bandsOver === 0 && heightFails === 0 && stateLines.length === 0 && loadErrors === 0;
const score = Math.round((rawLines + rawMissing * 2 + bandPctSum / 10 + heightFails * 2) * 10) / 10;

// ---- build the concise report ----
const vpTag = (set) => (set.size === cfg.viewports.length ? 'all viewports' : [...set].join(','));
const out = [];
out.push('=== UI DIFF REPORT (reference vs app) ===');
out.push(`Captured: ${new Date().toISOString().replace('T', ' ').slice(0, 19)} | routes: ${routes.map((r) => r.path).join(', ')} | scope: ${scopeBlocks.length ? 'blocks ' + scopeBlocks.join(',') : 'whole page'}`);
out.push(`RESULT: ${pass ? 'PASS' : 'FAIL'}  score=${score}  divergences=${divergenceCount}  missing=${missingCount}  regressions=${regressions}  pixelBandsOver=${bandsOver}`);
if (!pass) out.push('HOW TO USE: fix the FIRST items first (top-down). Later y/height offsets are often cascade. Touch only the listed component files.');

const body = [];
const sorted = [...items.values()].sort((a, b) => Number(b.regression) - Number(a.regression));
for (const it of sorted.slice(0, cfg.report.maxElements * 3)) {
  body.push(`${it.regression ? '[REGRESSION] ' : ''}${it.route} <${it.tag}> "${it.ident.slice(0, 40)}" [${vpTag(it.vps)}]`);
  for (const l of it.lines) body.push(`    ${l}`);
}
for (const m of missingItems.values()) body.push(`MISSING in app: ${m.route} <${m.tag}> "${m.ident.slice(0, 40)}" [${vpTag(m.vps)}]`);
for (const l of stateLines) body.push(l);
const pxLines = bandLines.filter((l) => /pixel diff/.test(l)).sort((a, b) => parseFloat(b.match(/: ([\d.]+)%/)[1]) - parseFloat(a.match(/: ([\d.]+)%/)[1]));
for (const l of bandLines.filter((x) => !/pixel diff/.test(x))) body.push(l);
for (const l of pxLines.slice(0, 5)) body.push(l);
if (pxLines.length > 5) body.push(`... ${pxLines.length - 5} more pixel-diff bands (shown: worst 5; they usually vanish once the items above are fixed)`);
const room = Math.max(10, cfg.report.maxLines - out.length - Math.min(advisory.size, 8) - 1);
out.push(...body.slice(0, room));
if (body.length > room) out.push(`... ${body.length - room} more lines omitted; fix the items above first and re-run.`);
if (advisory.size) { out.push('ADVISORY (non-gating):'); out.push(...[...advisory].slice(0, 8)); }
if (cropCount) out.push(`Crops (ref | app | diff): ${path.relative(repoRootSafe(), path.join(outDir, 'crops'))}`);
writeText(reportPath, '\ufeff' + out.join('\n') + '\n');

writeJson(path.join(outDir, 'ui-report.json'), {
  pass, score, divergences: divergenceCount, missing: missingCount, regressions, pixelBandsOver: bandsOver,
  scope: scopeBlocks, routes: routes.map((r) => r.path), timestamp: new Date().toISOString(),
});

if (pass && args.lock) {
  for (const [k, ids] of Object.entries(lockUpdates)) locked[k] = [...new Set([...(locked[k] || []), ...ids])];
  writeJson(lockPath, locked);
  console.log(`Locked ${Object.values(lockUpdates).reduce((n, a) => n + a.length, 0)} element(s) as passed baseline (${path.relative(repoRootSafe(), lockPath)}).`);
}

console.log(`UI VERIFY: ${pass ? 'PASS' : 'FAIL'} score=${score} divergences=${divergenceCount} missing=${missingCount} regressions=${regressions} pixelBandsOver=${bandsOver}`);
console.log(`Report: ${path.relative(repoRootSafe(), reportPath)}`);
process.exit(pass ? 0 : 1);

function repoRootSafe() { return process.cwd(); }
