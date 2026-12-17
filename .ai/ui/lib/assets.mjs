// Reference-site asset harvesting: pretty-print CSS, strip Astro scoping, extract tokens/breakpoints/fonts.
import crypto from 'node:crypto';

export function stripAstro(css) {
  return css
    .replace(/:where\(\[data-astro-cid-[\w-]+\]\)/g, '')
    .replace(/\[data-astro-cid-[\w-]+\]/g, '')
    .replace(/\.astro-[a-z0-9]{6,8}\b/gi, '');
}

export function prettyCss(input) {
  const css = input.replace(/\/\*[\s\S]*?\*\//g, '');
  let out = '';
  let depth = 0;
  let str = null;
  let paren = 0;
  const ind = () => '  '.repeat(depth);
  for (let i = 0; i < css.length; i++) {
    const c = css[i];
    if (str) {
      out += c;
      if (c === '\\') out += css[++i] || '';
      else if (c === str) str = null;
      continue;
    }
    if (c === '"' || c === "'") { str = c; out += c; continue; }
    if (c === '(') paren++;
    if (c === ')') paren = Math.max(0, paren - 1);
    if (paren > 0) { out += c; continue; }
    if (c === '{') { out = out.trimEnd() + ' {\n'; depth++; out += ind(); continue; }
    if (c === '}') { depth = Math.max(0, depth - 1); out = out.trimEnd() + '\n' + ind() + '}\n' + ind(); continue; }
    if (c === ';') { out += ';\n' + ind(); continue; }
    out += c;
  }
  return out.replace(/[ \t]+\n/g, '\n').replace(/\n\s*\n+/g, '\n\n').trim() + '\n';
}

// Split CSS text into top-level { prelude, body } blocks (statements without bodies are skipped).
export function splitBlocks(css) {
  const blocks = [];
  let depth = 0;
  let str = null;
  let start = 0;
  let bodyStart = -1;
  let prelude = '';
  for (let i = 0; i < css.length; i++) {
    const c = css[i];
    if (str) { if (c === '\\') i++; else if (c === str) str = null; continue; }
    if (c === '"' || c === "'") { str = c; continue; }
    if (c === '{') {
      if (depth === 0) { prelude = css.slice(start, i).trim(); bodyStart = i + 1; }
      depth++;
    } else if (c === '}') {
      depth--;
      if (depth === 0) { blocks.push({ prelude, body: css.slice(bodyStart, i) }); start = i + 1; }
    } else if (c === ';' && depth === 0) start = i + 1;
  }
  return blocks;
}

export function splitDecls(body) {
  const decls = [];
  let cur = '';
  let paren = 0;
  let str = null;
  for (let i = 0; i < body.length; i++) {
    const c = body[i];
    if (str) { cur += c; if (c === '\\') cur += body[++i] || ''; else if (c === str) str = null; continue; }
    if (c === '"' || c === "'") { str = c; cur += c; continue; }
    if (c === '(') paren++;
    if (c === ')') paren = Math.max(0, paren - 1);
    if (c === ';' && paren === 0) { if (cur.trim()) decls.push(cur.trim()); cur = ''; continue; }
    cur += c;
  }
  if (cur.trim()) decls.push(cur.trim());
  return decls.map((d) => {
    const i = d.indexOf(':');
    return i < 0 ? null : [d.slice(0, i).trim().toLowerCase(), d.slice(i + 1).trim()];
  }).filter(Boolean);
}

export function analyzeCss(cssList) {
  const rootVars = {};
  const media = new Set();
  const fontFaces = [];
  const visit = (css, baseUrl) => {
    for (const b of splitBlocks(css)) {
      const p = b.prelude;
      if (/^@media/i.test(p)) {
        media.add(p.replace(/^@media\s*/i, '').trim());
        visit(b.body, baseUrl);
      } else if (/^@(supports|layer|container)/i.test(p)) {
        visit(b.body, baseUrl);
      } else if (/^@font-face/i.test(p)) {
        const d = Object.fromEntries(splitDecls(b.body));
        fontFaces.push({ decls: d, baseUrl });
      } else if (/(^|,)\s*(:root|html)\s*(,|$)/i.test(p)) {
        for (const [k, v] of splitDecls(b.body)) if (k.startsWith('--')) rootVars[k] = v;
      }
    }
  };
  for (const { css, url } of cssList) visit(css, url);
  const breakpoints = new Set();
  for (const m of media) for (const x of m.matchAll(/(-?\d*\.?\d+)(px|em|rem)/g)) breakpoints.add(`${x[1]}${x[2]}`);
  return { rootVars, media: [...media], breakpoints: [...breakpoints], fontFaces };
}

export function pickFontSource(src, baseUrl) {
  const found = [];
  for (const m of src.matchAll(/url\(\s*(['"]?)(.*?)\1\s*\)\s*(?:format\(\s*['"]?([\w-]+)['"]?\s*\))?/gi)) {
    if (m[2].startsWith('data:')) continue;
    let resolved;
    try { resolved = new URL(m[2], baseUrl).toString(); } catch { continue; }
    found.push({ url: resolved, format: (m[3] || '').toLowerCase() });
  }
  return found.find((f) => f.format === 'woff2') || found.find((f) => /\.woff2(\?|$)/i.test(f.url)) || found[0] || null;
}

export function fontFileName(url) {
  const u = new URL(url);
  const base = decodeURIComponent(u.pathname.split('/').pop() || 'font').replace(/[^\w.-]+/g, '_');
  const hash = crypto.createHash('sha1').update(url).digest('hex').slice(0, 6);
  const dot = base.lastIndexOf('.');
  return dot > 0 ? `${base.slice(0, dot)}.${hash}${base.slice(dot)}` : `${base}.${hash}`;
}

