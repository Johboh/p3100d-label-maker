// Labels, and the strip they are printed on.
// A drawn label is { width, dots }: dots has width * 64 bytes, row by row from the top, 1 = black.

export const HEAD = 64;    // dots across the tape: 9 mm in the middle of the 12 mm tape
export const DOTS_PER_MM = 180 / 25.4;    // measured on a real print with a ruler
export const MAX_ROWS = 56000;    // 7.9 m; the print command cannot describe more than 65535 rows
export const TAPE_MM = 12;
export const BOX_MM = {
  width: 21.1,
  height: 17.5
};    // room on the lid of an SMD box: width measured, height estimated from a photo
export const BLANK_ENDS_CM = 5;
export const ASK_FROM_CM = 30;
export const LIMITS = {
  size: [20, 110],
  length: [0, 500],
  copies: [1, 99]
};
export const CUT = {
  none: 0,
  between: 1,
  everywhere: 2
};    // everywhere: also before the first and after the last label
const TAIL = 6;    // blank rows, so the end margin equals the phone app's

export const dots = mm => Math.round(mm * DOTS_PER_MM);

export function newLabel(values) {
  return { line1: '', line2: '', line3: '', size: 100, bold: true, font: '', length: 0, copies: 1, ...values };
}

export function labelText(label) {
  return [label.line1, label.line2, label.line3].join('\n').replace(/[\n ]+$/, '');
}

export const isEmpty = label => labelText(label).trim() === '';

// Labels with the same key look the same.
export const labelKey = l => JSON.stringify([labelText(l), l.font, l.bold, l.size, l.length]);

export function offsets(labels, gapMm, cut) {
  const gap = dots(gapMm), half = Math.floor(gap / 2), ends = cut === CUT.everywhere && labels.length > 0;
  const at = [];
  let total = ends ? half : 0;
  labels.forEach((label, i) => {
    if (i > 0) total += gap;
    at.push(total);
    total += label.width;
  });
  if (ends) total += gap - half + 1;
  return { at, total };
}

// The rows with a cutting line. All labels get the same distance to the lines around them.
export function cutRows(labels, gapMm, cut) {
  const { at, total } = offsets(labels, gapMm, cut), half = Math.floor(dots(gapMm) / 2);
  const rows = at.filter((_, i) => cut === CUT.everywhere || (cut === CUT.between && i > 0)).map(row => row - half);
  if (cut === CUT.everywhere && at.length > 0) rows.push(total - 1);
  return rows;
}

// Rotated 90 degrees clockwise: one 8-byte row per dot of label length, highest bit first, 1 = black.
export function toRaster(label) {
  const data = new Uint8Array(label.width * 8);
  for (let r = 0; r < label.width; r++)
    for (let c = 0; c < HEAD; c++)
      if (label.dots[(HEAD - 1 - c) * label.width + r]) data[r * 8 + (c >> 3)] |= 0x80 >> (c % 8);
  return data;
}

export function buildStrip(labels, gapMm, cut) {
  const { at, total } = offsets(labels, gapMm, cut);
  if (total + TAIL > MAX_ROWS) throw new Error('That is more than 7.9 m of tape. Print fewer labels at a time.');
  const data = new Uint8Array((total + TAIL) * 8);
  labels.forEach((label, i) => data.set(toRaster(label), at[i] * 8));
  for (const row of cutRows(labels, gapMm, cut))
    for (let c = 0; c < 8; c++) data[row * 8 + c] |= 0xF0;
  return data;
}

// The width of a label after cutting, in mm with one decimal. Cuts are made in the middle of the space, where the cutting lines are.
export const cutWidth = (label, gapMm) => Math.round((label.width + dots(gapMm)) / DOTS_PER_MM * 10) / 10;
export const fitsBox = (label, gapMm) => cutWidth(label, gapMm) <= BOX_MM.width;

export const tapeCm = rows => rows / DOTS_PER_MM / 10;

// The question to ask before printing, or null when no question is needed.
export function printQuestion(count, rows) {
  const cm = tapeCm(rows) + BLANK_ENDS_CM;
  if (cm < ASK_FROM_CM) return null;
  return 'This is a long strip. Print ' + count + (count === 1 ? ' label' : ' labels') + ', using about ' + cm.toFixed(0) + ' cm of tape?';
}
