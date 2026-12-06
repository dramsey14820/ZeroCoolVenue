// Pixel diff, banding and crop helpers (pngjs + pixelmatch).
import fs from 'node:fs';
import path from 'node:path';
import pngjs from 'pngjs';
import pixelmatch from 'pixelmatch';

const { PNG } = pngjs;

export const decode = (buf) => PNG.sync.read(buf);
export const encode = (png) => PNG.sync.write(png);

function pad(png, w, h) {
  if (png.width === w && png.height === h) return png;
  const out = new PNG({ width: w, height: h });
  out.data.fill(255);
  PNG.bitblt(png, out, 0, 0, Math.min(png.width, w), Math.min(png.height, h), 0, 0);
  return out;
}

export function diffImages(refBuf, appBuf, opts) {
  const a = decode(refBuf);
  const b = decode(appBuf);
  const w = Math.max(a.width, b.width);
  const h = Math.max(a.height, b.height);
  const A = pad(a, w, h);
  const B = pad(b, w, h);
  const D = new PNG({ width: w, height: h });
  pixelmatch(A.data, B.data, D.data, w, h, { threshold: opts.pixelThreshold, includeAA: false, diffColor: [255, 0, 255] });

  // per-band diff percentage (a pixel counts if its diff colour is the magenta marker)
  const bandH = opts.bandHeight;
  const bands = [];
  for (let y0 = 0; y0 < h; y0 += bandH) {
    const y1 = Math.min(h, y0 + bandH);
    let diff = 0;
    for (let y = y0; y < y1; y++) {
      for (let x = 0; x < w; x++) {
        const i = (y * w + x) * 4;
        if (D.data[i] === 255 && D.data[i + 1] === 0 && D.data[i + 2] === 255) diff++;
      }
    }
    bands.push({ y0, y1, percent: (diff / ((y1 - y0) * w)) * 100 });
  }
  return { ref: A, app: B, diff: D, bands, refSize: { w: a.width, h: a.height }, appSize: { w: b.width, h: b.height } };
}

function crop(png, x, y, w, h) {
  const cx = Math.max(0, Math.min(png.width - 1, x));
  const cy = Math.max(0, Math.min(png.height - 1, y));
  const cw = Math.max(1, Math.min(png.width - cx, w));
  const ch = Math.max(1, Math.min(png.height - cy, h));
  const out = new PNG({ width: cw, height: ch });
  PNG.bitblt(png, out, cx, cy, cw, ch, 0, 0);
  return out;
}

// Side-by-side crop: reference | app | diff
export function writeCrop(file, imgs, box, margin = 40) {
  const x = box.x - margin;
  const y = box.y - margin;
  const w = Math.min(box.w + margin * 2, 900);
  const h = Math.min(box.h + margin * 2, 700);
  const parts = [crop(imgs.ref, x, y, w, h), crop(imgs.app, x, y, w, h), crop(imgs.diff, x, y, w, h)];
  const gutter = 8;
  const W = parts.reduce((s, p) => s + p.width, 0) + gutter * 2;
  const H = Math.max(...parts.map((p) => p.height));
  const out = new PNG({ width: W, height: H });
  out.data.fill(200);
  let ox = 0;
  for (const p of parts) { PNG.bitblt(p, out, 0, 0, p.width, p.height, ox, 0); ox += p.width + gutter; }
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, encode(out));
}

