// Draws labels as black and white dots, with the same layout rules as LabelRenderer in LabelPrinter.cs.
import {dots, HEAD, labelText} from './labels.js';

const SAFE_HEIGHT = 56;    // 8 mm; the phone app uses about the same
const END_MARGIN = 8;      // 1 mm at each end in automatic length
const MAX_LENGTH = 8000;    // 1 m
const EM = 100;
const FINE = 4;    // drawn this many times larger, because browsers make the edges of small text lighter

// Shown in the font list when they are installed. The first one is used for new labels.
const FONTS = [
  'Segoe UI',        'Helvetica Neue', 'Roboto',   'Noto Sans',       'Arial',        'Arial Narrow', 'Bahnschrift',
  'Calibri',         'Cambria',        'Consolas', 'Courier New',     'DejaVu Sans',  'Georgia',      'Impact',
  'Liberation Sans', 'Menlo',          'Tahoma',   'Times New Roman', 'Trebuchet MS', 'Ubuntu',       'Verdana'
];

const canvas = document.createElement('canvas');
const ctx = canvas.getContext('2d', { willReadFrequently: true });

const cssFont = (name, bold) => (bold ? 'bold ' : '') + EM + 'px "' + name.replace(/["\\]/g, '') + '"';

// A font is there when it changes the width of a text, compared with two very different standard fonts.
export function hasFont(name) {
  return ['monospace', 'serif'].some(standard => {
    ctx.font = EM + 'px ' + standard;
    const width = ctx.measureText('mmWWii10\u00B5').width;
    ctx.font = cssFont(name) + ', ' + standard;
    return ctx.measureText('mmWWii10\u00B5').width !== width;
  });
}

export function installedFonts() {
  const found = FONTS.filter(hasFont);
  return found.length > 0 ? found : ['sans-serif'];
}

export function draw(label) {
  const lines = labelText(label).split('\n');
  const font = label.font === 'sans-serif' ? (label.bold ? 'bold ' : '') + EM + 'px sans-serif' : cssFont(label.font, label.bold) + ', sans-serif';
  const prepare = () => {
    ctx.font = font;
    ctx.textRendering = 'geometricPrecision';
  };
  prepare();
  const capital = ctx.measureText('H'), step = capital.fontBoundingBoxAscent + capital.fontBoundingBoxDescent;
  let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity;
  lines.forEach((line, i) => {
    const y = i * step, m = ctx.measureText(line);
    // A reference capital keeps "ace" the same size as "Hello".
    top = Math.min(top, y - capital.actualBoundingBoxAscent);
    bottom = Math.max(bottom, y + capital.actualBoundingBoxDescent);
    if (line.trim() === '') return;
    left = Math.min(left, -m.actualBoundingBoxLeft);
    right = Math.max(right, m.actualBoundingBoxRight);
    top = Math.min(top, y - m.actualBoundingBoxAscent);
    bottom = Math.max(bottom, y + m.actualBoundingBoxDescent);
  });
  const textWidth = right - left;
  let scale = SAFE_HEIGHT * label.size / 100 / (bottom - top);
  const width = Math.min(MAX_LENGTH, label.length > 0 ? dots(label.length) : Math.ceil(textWidth * scale) + 2 * END_MARGIN);
  // With a fixed length, shrink the text if it would not fit.
  if (textWidth * scale > width - 8) scale = (width - 8) / textWidth;

  canvas.width = width * FINE;    // also clears the canvas and its settings
  canvas.height = HEAD * FINE;
  prepare();
  const large = scale * FINE;
  ctx.setTransform(large, 0, 0, large, width * FINE / 2 - large * (left + right) / 2, HEAD * FINE / 2 - large * (top + bottom) / 2);
  lines.forEach((line, i) => ctx.fillText(line, 0, i * step));
  const pixels = ctx.getImageData(0, 0, width * FINE, HEAD * FINE).data, result = { width, dots: new Uint8Array(width * HEAD) };
  // A dot is black when at least half of it is covered.
  for (let y = 0; y < HEAD; y++)
    for (let x = 0; x < width; x++) {
      let ink = 0;
      for (let v = 0; v < FINE; v++)
        for (let h = 0; h < FINE; h++) ink += pixels[((y * FINE + v) * width * FINE + x * FINE + h) * 4 + 3];
      if (ink * 2 >= 255 * FINE * FINE) result.dots[y * width + x] = 1;
    }
  return result;
}
