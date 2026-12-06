// Shared helpers for the ZeroCool UI tools: config, browser setup, deterministic capture, DOM extraction.
import fs from 'node:fs';
import path from 'node:path';
import { chromium } from 'playwright';

export const repoRoot = process.cwd();

export const DEFAULTS = {
  referenceUrl: '',
  appUrl: 'http://localhost:5099',
  app: { start: '', cwd: '.', readyPath: '/', timeoutSec: 180, reuseRunning: false },
  build: { enabled: true, target: '' },
  routes: 'auto',
  excludeRoutes: [],
  maxPages: 30,
  routeMap: {},
  viewports: [
    { name: 'mobile', width: 375, height: 812 },
    { name: 'tablet', width: 768, height: 1024 },
    { name: 'desktop', width: 1280, height: 800 },
  ],
  colorScheme: 'light',
  browserChannel: '',
  blockHosts: ['google-analytics.com', 'googletagmanager.com', 'doubleclick.net', 'facebook.net', 'hotjar.com', 'clarity.ms'],
  hideSelectors: [],
  elementMap: [],
  interactions: [],
  tolerance: { length: 1, box: 2, track: 2, bandPercent: 0.5, pageHeight: 4, pixelThreshold: 0.1, pixelGate: true },
  report: { maxLines: 70, maxElements: 12, bandHeight: 400, crops: 3 },
  referenceDir: '.ai/ui/reference',
  outDir: '.ai/ui/out',
  fontUrlPrefix: '/fonts/',
  axe: { enabled: true },
};

function readJson(file) {
  let text = fs.readFileSync(file, 'utf8');
  if (text.charCodeAt(0) === 0xfeff) text = text.slice(1);
  return JSON.parse(text);
}

function merge(base, over) {
  if (Array.isArray(base) || typeof base !== 'object' || base === null) return over === undefined ? base : over;
  const out = { ...base };
  for (const k of Object.keys(over || {})) {
    out[k] = (base[k] && typeof base[k] === 'object' && !Array.isArray(base[k])) ? merge(base[k], over[k]) : over[k];
  }
  return out;
}

export function loadConfig(file = '.ai/ui/ui.config.json') {
  const full = path.resolve(repoRoot, file);
  if (!fs.existsSync(full)) throw new Error(`UI config not found: ${full}`);
  return merge(DEFAULTS, readJson(full));
}

export function parseArgs(argv) {
  const args = { _: [] };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a.startsWith('--')) {
      const key = a.slice(2);
      const next = argv[i + 1];
      if (next === undefined || next.startsWith('--')) args[key] = true;
      else { args[key] = args[key] === undefined ? next : [].concat(args[key], next); i++; }
    } else args._.push(a);
  }
  return args;
}

export const list = (v) => (v === undefined || v === true ? [] : [].concat(v)).flatMap((s) => String(s).split(',')).map((s) => s.trim()).filter(Boolean);

export function routeSlug(route) {
  if (route === '/' || route === '') return 'home';
  return route.replace(/^\/+|\/+$/g, '').replace(/[^a-zA-Z0-9]+/g, '-').replace(/^-+|-+$/g, '').toLowerCase() || 'home';
}

export const ensureDir = (d) => { fs.mkdirSync(d, { recursive: true }); return d; };
export const abs = (p) => path.resolve(repoRoot, p);
export const writeText = (file, text) => { ensureDir(path.dirname(file)); fs.writeFileSync(file, text, 'utf8'); };
export const writeJson = (file, obj) => writeText(file, JSON.stringify(obj, null, 2));
export const readJsonFile = (file) => readJson(file);

export async function launchBrowser(cfg) {
  const opts = { headless: true };
  if (cfg.browserChannel) opts.channel = cfg.browserChannel;
  return chromium.launch(opts);
}

// Properties compared between reference and app. Longhands only (shorthands are unreliable in computed style).
export const STYLE_PROPS = [
  'display', 'position',
  'margin-top', 'margin-right', 'margin-bottom', 'margin-left',
  'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
  'font-family', 'font-size', 'font-weight', 'font-style', 'line-height', 'letter-spacing',
  'text-align', 'text-transform', 'text-decoration-line',
  'color', 'background-color',
  'border-top-width', 'border-right-width', 'border-bottom-width', 'border-left-width', 'border-top-color',
  'border-top-left-radius', 'border-bottom-right-radius',
  'box-shadow', 'opacity',
  'row-gap', 'column-gap', 'grid-template-columns', 'flex-direction', 'flex-wrap', 'justify-content', 'align-items',
  'object-fit',
];

export async function newPage(browser, vp, cfg, { collectRuntime = false } = {}) {
  const context = await browser.newContext({
    viewport: { width: vp.width, height: vp.height },
    deviceScaleFactor: 1,
    colorScheme: cfg.colorScheme,
    reducedMotion: 'reduce',
    isMobile: !!vp.mobile,
    hasTouch: !!vp.mobile,
    ignoreHTTPSErrors: true,
  });
  const page = await context.newPage();
  const block = cfg.blockHosts || [];
  if (block.length) {
    await page.route('**/*', (route) => {
      const url = route.request().url();
      if (block.some((h) => url.includes(h))) return route.abort();
      return route.continue();
    });
  }
  const runtime = [];
  if (collectRuntime) {
    page.on('console', (m) => { if (m.type() === 'error') runtime.push(`console.error: ${m.text().slice(0, 160)}`); });
    page.on('pageerror', (e) => runtime.push(`pageerror: ${String(e.message).slice(0, 160)}`));
    page.on('requestfailed', (r) => runtime.push(`request failed: ${r.url().slice(0, 140)}`));
    page.on('response', (r) => { if (r.status() >= 400) runtime.push(`HTTP ${r.status()}: ${r.url().slice(0, 140)}`); });
  }
  return { context, page, runtime };
}

export async function loadAndSettle(page, url, cfg) {
  try {
    await page.goto(url, { waitUntil: 'networkidle', timeout: 60000 });
  } catch (e) {
    // SignalR / long-poll connections can prevent networkidle; fall back to load.
    await page.goto(url, { waitUntil: 'load', timeout: 60000 });
    await page.waitForTimeout(1500);
  }
  const hide = (cfg.hideSelectors || []).map((s) => `${s}{display:none !important}`).join('\n');
  await page.addStyleTag({
    content: `*,*::before,*::after{animation:none !important;transition:none !important;caret-color:transparent !important;scroll-behavior:auto !important}\n${hide}`,
  });
  await page.evaluate(() => document.fonts && document.fonts.ready);
  // scroll through the page to trigger lazy content, then return to the top
  await page.evaluate(async () => {
    const step = Math.max(200, window.innerHeight - 100);
    for (let i = 0; i < 60; i++) {
      window.scrollBy(0, step);
      await new Promise((r) => setTimeout(r, 60));
      if (window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 2) break;
    }
    window.scrollTo(0, 0);
  });
  await page.waitForTimeout(250);
}

// Runs inside the browser. Must be self-contained.
export function extractInPage(arg) {
  const { props, extra, maxText } = arg;
  const SEL = 'header,nav,main,section,article,aside,footer,h1,h2,h3,h4,h5,h6,p,a,button,img,li,ul,ol,input,textarea,select,label,figure,figcaption,form,table,blockquote';
  const norm = (s) => (s || '').replace(/\s+/g, ' ').trim();
  const all = Array.from(document.querySelectorAll(SEL));
  const extraMap = new Map();
  for (const x of extra) {
    let el = null;
    try { el = document.querySelector(x.selector); } catch (e) { el = null; }
    if (el) extraMap.set(el, x.key);
  }
  for (const el of extraMap.keys()) if (!all.includes(el)) all.push(el);
  all.sort((a, b) => (a === b ? 0 : (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1)));

  const out = [];
  const idx = new Map();
  for (const el of all) {
    const cs = getComputedStyle(el);
    const r = el.getBoundingClientRect();
    if (cs.display === 'none' || cs.visibility === 'hidden' || r.width <= 0 || r.height <= 0) continue;
    const tag = el.tagName.toLowerCase();
    let ident = norm(el.textContent).slice(0, maxText);
    if (tag === 'img') ident = el.getAttribute('alt') || (el.getAttribute('src') || '').split('?')[0].split('/').pop() || '';
    if (tag === 'input' || tag === 'textarea' || tag === 'select') ident = el.getAttribute('placeholder') || el.getAttribute('name') || el.getAttribute('type') || '';
    const style = {};
    for (const p of props) style[p] = cs.getPropertyValue(p);
    let parent = -1;
    let direct = false;
    let p = el.parentElement;
    if (p && idx.has(p)) direct = true;
    while (p && parent < 0) { if (idx.has(p)) parent = idx.get(p); p = p.parentElement; }
    idx.set(el, out.length);
    out.push({
      i: out.length, tag, ident, mapKey: extraMap.get(el) || null, parent, direct,
      box: { x: Math.round(r.x + window.scrollX), y: Math.round(r.y + window.scrollY), w: Math.round(r.width), h: Math.round(r.height) },
      style,
    });
  }

  // Top-level visual blocks (header / each section / footer ...) used for slice scoping.
  const skip = new Set(['SCRIPT', 'STYLE', 'LINK', 'TEMPLATE', 'NOSCRIPT', 'META']);
  const visKids = (el) => Array.from(el.children).filter((c) => {
    if (skip.has(c.tagName)) return false;
    const s = getComputedStyle(c);
    const r = c.getBoundingClientRect();
    return s.display !== 'none' && r.width > 0 && r.height > 0;
  });
  const hasOwnText = (el) => Array.from(el.childNodes).some((n) => n.nodeType === 3 && n.textContent.trim().length > 0);
  const blocks = [];
  const walk = (el, depth) => {
    const kids = visKids(el);
    for (const k of kids) {
      const kk = visKids(k);
      const wrapper = k.tagName === 'MAIN' || (k.tagName === 'DIV' && kk.length >= 1 && !hasOwnText(k) && (kids.length === 1 || kk.length >= 3));
      if (wrapper && depth < 5) { walk(k, depth + 1); continue; }
      const r = k.getBoundingClientRect();
      blocks.push({
        n: blocks.length + 1, tag: k.tagName.toLowerCase(),
        label: norm(k.textContent).slice(0, 40),
        y: Math.round(r.y + window.scrollY), h: Math.round(r.height),
      });
    }
  };
  walk(document.body, 0);

  return {
    elements: out,
    blocks,
    doc: { w: document.documentElement.scrollWidth, h: Math.max(document.documentElement.scrollHeight, document.body.scrollHeight) },
  };
}

export async function extract(page, cfg, side) {
  const extra = (cfg.elementMap || []).map((m) => ({ key: m.name, selector: side === 'ref' ? m.ref : m.app })).filter((x) => x.selector);
  return page.evaluate(extractInPage, { props: STYLE_PROPS, extra, maxText: 60 });
}

export async function screenshot(page) {
  return page.screenshot({ fullPage: true, animations: 'disabled' });
}

// Perform a configured interaction and return computed styles of the target element afterwards.
export async function runInteraction(page, it, selector) {
  const loc = page.locator(selector).first();
  if (!(await loc.count())) return null;
  try {
    if (it.action === 'hover') await loc.hover({ timeout: 5000 });
    else if (it.action === 'focus') await loc.focus({ timeout: 5000 });
    else if (it.action === 'click') await loc.click({ timeout: 5000 });
    await page.waitForTimeout(300);
    return await loc.evaluate((el, props) => {
      const cs = getComputedStyle(el);
      const o = {};
      for (const p of props) o[p] = cs.getPropertyValue(p);
      return o;
    }, STYLE_PROPS);
  } catch (e) {
    return null;
  }
}
