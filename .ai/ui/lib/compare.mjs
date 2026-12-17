// Deterministic comparison of reference vs app: element pairing, computed-style / box diffs, cascade suppression.
//
// Cascade suppression: a box difference (x / y / width / height) is only reported when it is NOT explained by
// differences already visible on the parent, the previous sibling, or the children (margins, padding, gap,
// heights). The goal is that the report lists root causes first and consequences not at all.

const INHERITED = new Set(['font-family', 'font-size', 'font-weight', 'font-style', 'line-height', 'letter-spacing', 'text-align', 'text-transform', 'color']);
const norm = (s) => (s || '').replace(/\s+/g, ' ').trim().toLowerCase();

export function keyOf(e) {
  if (e.mapKey) return `map:${e.mapKey}`;
  const id = norm(e.ident).slice(0, 40);
  if (!id && !['img', 'input', 'textarea', 'select'].includes(e.tag)) return null;
  return `${e.tag}|${id}`;
}

const px = (v) => {
  const m = /^(-?\d*\.?\d+)px$/.exec(String(v).trim());
  return m ? parseFloat(m[1]) : null;
};
const normColor = (v) => String(v).replace(/\s+/g, '').replace('rgba(0,0,0,0)', 'transparent');

export function propEqual(prop, a, b, tol) {
  if (a === undefined || b === undefined) return true;
  if (prop === 'font-family') {
    const f = (v) => v.split(',')[0].replace(/["']/g, '').trim().toLowerCase();
    return f(a) === f(b);
  }
  if (/color$/.test(prop) || prop === 'box-shadow') return normColor(a) === normColor(b);
  const ta = String(a).trim().split(/\s+/);
  const tb = String(b).trim().split(/\s+/);
  if (ta.length === tb.length && ta.every((t, i) => px(t) !== null && px(tb[i]) !== null)) {
    const t = prop === 'grid-template-columns' ? tol.track : tol.length;
    return ta.every((x, i) => Math.abs(px(x) - px(tb[i])) <= t);
  }
  return String(a).trim() === String(b).trim();
}

function pairUp(refEls, appEls) {
  const byKey = new Map();
  for (const e of appEls) {
    const k = keyOf(e);
    if (!k) continue;
    if (!byKey.has(k)) byKey.set(k, []);
    byKey.get(k).push(e);
  }
  const used = new Map();
  const pairs = [];
  const missing = [];
  for (const r of refEls) {
    const k = keyOf(r);
    if (!k) continue;
    const n = used.get(k) || 0;
    used.set(k, n + 1);
    const a = (byKey.get(k) || [])[n];
    const id = `${k}#${n}`;
    if (a) pairs.push({ id, ref: r, app: a });
    else missing.push({ id, ref: r });
  }
  return { pairs, missing };
}

// delta (app - ref) of a px-valued computed property; 0 when not comparable (auto, normal, ...)
const dProp = (p, prop) => {
  const a = px(p.app.style[prop]);
  const r = px(p.ref.style[prop]);
  return a === null || r === null ? 0 : a - r;
};

/**
 * @param {object} ref   {elements, blocks, doc}
 * @param {object} app   {elements, blocks, doc}
 * @param {object} o     {tol, scopeBlocks:number[], locked:Set<string>}
 */
export function compareElements(ref, app, o) {
  const { tol } = o;
  const slack = tol.box + 1;
  const { pairs, missing } = pairUp(ref.elements, app.elements);
  const scopeRanges = (o.scopeBlocks || []).map((n) => ref.blocks.find((b) => b.n === n)).filter(Boolean);
  const inScope = (box) => {
    if (!scopeRanges.length) return true;
    const cy = box.y + box.h / 2;
    return scopeRanges.some((b) => cy >= b.y && cy < b.y + b.h + 1);
  };

  const byRefIdx = new Map();
  for (const p of pairs) {
    byRefIdx.set(p.ref.i, p);
    p.dx = p.app.box.x - p.ref.box.x;
    p.dy = p.app.box.y - p.ref.box.y;
    p.dw = p.app.box.w - p.ref.box.w;
    p.dh = p.app.box.h - p.ref.box.h;
    p.styleDiffs = [];
    for (const prop of Object.keys(p.ref.style)) {
      if (!propEqual(prop, p.ref.style[prop], p.app.style[prop], tol)) {
        p.styleDiffs.push({ prop, expected: p.ref.style[prop], actual: p.app.style[prop] });
      }
    }
    p.inline = p.ref.style.display === 'inline' || p.app.style.display === 'inline';
  }
  const directParent = (p) => {
    if (p.ref.parent < 0 || !p.ref.direct || !p.app.direct) return null;
    const par = byRefIdx.get(p.ref.parent);
    return par && p.app.parent === par.app.i ? par : null;
  };
  const childrenOf = (p) => pairs.filter((c) => c.ref.parent === p.ref.i && directParent(c) === p && !c.inline);

  const divergences = [];
  const seen = [];
  const lastBySibling = new Map(); // ref.parent -> last pair seen with that parent
  // nearest earlier element that lies fully above `p` (used when there is no direct extracted parent)
  const aboveOf = (p) => {
    let best = null;
    let bestBottom = -Infinity;
    for (let i = seen.length - 1; i >= 0; i--) {
      const q = seen[i];
      if (q.inline) continue;
      const bottom = q.ref.box.y + q.ref.box.h;
      const overlapX = q.ref.box.x < p.ref.box.x + p.ref.box.w && q.ref.box.x + q.ref.box.w > p.ref.box.x;
      if (bottom <= p.ref.box.y + tol.box && overlapX && bottom > bestBottom) { best = q; bestBottom = bottom; }
    }
    return best;
  };
  for (const p of pairs) {
    const rb = p.ref.box;
    const ab = p.app.box;
    const lines = [];
    const par = directParent(p);
    const prevSib = lastBySibling.get(p.ref.parent);
    lastBySibling.set(p.ref.parent, p);

    if (!p.inline) {
      // ---- y ----
      const above = par ? null : aboveOf(p);
      let predDy = above ? above.dy + above.dh : 0;
      let predDx = 0;
      if (par) {
        const stacked = prevSib && directParent(prevSib) === par && prevSib.ref.box.y + prevSib.ref.box.h <= rb.y + tol.box;
        const sideBySide = prevSib && directParent(prevSib) === par && !stacked;
        const parTopShift = par.dy + dProp(par, 'padding-top') + dProp(par, 'border-top-width');
        const parLeftShift = par.dx + dProp(par, 'padding-left') + dProp(par, 'border-left-width');
        if (stacked) {
          predDy = prevSib.dy + prevSib.dh + dProp(prevSib, 'margin-bottom') + dProp(p, 'margin-top') + dProp(par, 'row-gap');
          predDx = parLeftShift + dProp(p, 'margin-left');
        } else if (sideBySide) {
          predDy = parTopShift + dProp(p, 'margin-top');
          predDx = prevSib.dx + prevSib.dw + dProp(prevSib, 'margin-right') + dProp(p, 'margin-left') + dProp(par, 'column-gap');
        } else {
          predDy = parTopShift + dProp(p, 'margin-top');
          predDx = parLeftShift + dProp(p, 'margin-left');
        }
      }
      if (Math.abs(p.dy - predDy) > slack) lines.push(`y: expected ${rb.y}, actual ${ab.y} (delta ${p.dy >= 0 ? '+' : ''}${p.dy})`);
      const centerStable = p.dw !== 0 && Math.abs(p.dx + p.dw / 2) <= slack;
      if (Math.abs(p.dx - predDx) > slack && !centerStable) lines.push(`x: expected ${rb.x}, actual ${ab.x} (delta ${p.dx >= 0 ? '+' : ''}${p.dx})`);

      // ---- width ----
      let widthExplained = false;
      if (par && Math.abs(p.dw) > tol.box) {
        const predDw = par.dw - dProp(par, 'padding-left') - dProp(par, 'padding-right') - dProp(par, 'border-left-width') - dProp(par, 'border-right-width') - dProp(p, 'margin-left') - dProp(p, 'margin-right');
        if (Math.abs(p.dw - predDw) <= slack && p.ref.style.display !== 'inline-block') widthExplained = true;
        const prevGap = dProp(par, 'column-gap');
        if (!widthExplained && prevGap !== 0 && Math.abs(p.dw) <= Math.abs(prevGap) * 2) widthExplained = true; // grid/flex gap changes resize items
        if (!widthExplained && par.styleDiffs.some((d) => d.prop === 'grid-template-columns')) widthExplained = true;
      }
      if (Math.abs(p.dw) > tol.box && !widthExplained) lines.push(`width: expected ${rb.w}px, actual ${ab.w}px`);

      // ---- height ----
      let heightExplained = false;
      if (Math.abs(p.dh) > tol.box) {
        const kids = childrenOf(p);
        const own = dProp(p, 'padding-top') + dProp(p, 'padding-bottom') + dProp(p, 'border-top-width') + dProp(p, 'border-bottom-width');
        if (kids.length) {
          // group children into visual rows (same reference y); a row is as tall as its tallest child
          const rows = [];
          for (const c of kids) {
            const d = c.dh + dProp(c, 'margin-top') + dProp(c, 'margin-bottom');
            const row = rows.find((r) => Math.abs(r.y - c.ref.box.y) <= tol.box);
            if (row) row.d = Math.max(row.d, d); else rows.push({ y: c.ref.box.y, d });
          }
          const pred = rows.reduce((s, r) => s + r.d, 0) + dProp(p, 'row-gap') * Math.max(0, rows.length - 1) + own;
          const predNoGap = rows.reduce((s, r) => s + r.d, 0) + own;
          if (Math.abs(p.dh - pred) <= slack || Math.abs(p.dh - predNoGap) <= slack) heightExplained = true;
        } else if (p.styleDiffs.some((d) => ['font-size', 'line-height', 'padding-top', 'padding-bottom', 'border-top-width', 'border-bottom-width', 'letter-spacing'].includes(d.prop))) {
          heightExplained = true;
        } else if (par && Math.abs(p.dw) > tol.box) {
          heightExplained = true; // text re-wrapped because the width differs; width is the cause
        }
      }
      if (Math.abs(p.dh) > tol.box && !heightExplained) lines.push(`height: expected ${rb.h}px, actual ${ab.h}px`);
    }
    seen.push(p);

    const parentPair = p.ref.parent >= 0 ? byRefIdx.get(p.ref.parent) : null;
    const parentDiffs = parentPair ? parentPair.styleDiffs : [];
    const hasGapOrWidthDiff = Math.abs(p.dw) > tol.box || p.styleDiffs.some((x) => x.prop === 'column-gap' || x.prop === 'padding-left' || x.prop === 'padding-right');
    for (const d of p.styleDiffs) {
      if (INHERITED.has(d.prop) && parentDiffs.some((pd) => pd.prop === d.prop && pd.expected === d.expected && pd.actual === d.actual)) continue;
      // Resolved px tracks in grid-template-columns shift whenever column-gap or container width differs; suppress if column count matches so models keep repeat(N, 1fr).
      if (d.prop === 'grid-template-columns' && hasGapOrWidthDiff) {
        const refTracks = String(d.expected).trim().split(/\s+/).length;
        const appTracks = String(d.actual).trim().split(/\s+/).length;
        if (refTracks === appTracks) continue;
      }
      lines.push(`${d.prop}: expected ${d.expected}, actual ${d.actual}`);
    }
    const regression = o.locked ? o.locked.has(p.id) : false;
    p.reported = lines.length > 0;
    if (!lines.length) continue;
    if (!inScope(rb) && !regression) continue;
    divergences.push({ id: p.id, tag: p.ref.tag, ident: p.ref.ident, refY: rb.y, box: rb, lines, regression });
  }

  const missingScoped = missing
    .filter((m) => m.ref.tag !== 'div' && inScope(m.ref.box))
    .map((m) => ({ id: m.id, tag: m.ref.tag, ident: m.ref.ident, refY: m.ref.box.y, box: m.ref.box }));
  const pairedClean = pairs.filter((p) => !p.reported && inScope(p.ref.box)).map((p) => p.id);
  return { divergences, missing: missingScoped, pairedClean, scopeRanges, pairCount: pairs.length };
}

export function compareState(refStyle, appStyle, tol) {
  const lines = [];
  if (!appStyle) return lines;
  for (const prop of Object.keys(refStyle)) {
    if (!propEqual(prop, refStyle[prop], appStyle[prop], tol)) lines.push(`${prop}: expected ${refStyle[prop]}, actual ${appStyle[prop]}`);
  }
  return lines;
}
