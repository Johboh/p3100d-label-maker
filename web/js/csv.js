// Reads and writes label lists. Columns: line1, line2, line3, size, bold, font, length, copies.
import {isEmpty, LIMITS, newLabel} from './labels.js';

const COLUMNS = ['line1', 'line2', 'line3', 'size', 'bold', 'font', 'length', 'copies'];

// Text of a CSV file in any of the usual encodings.
export function decode(bytes) {
  if (bytes[0] === 0x50 && bytes[1] === 0x4B) throw new Error('This is an Excel file. Save it as CSV first.');
  if (bytes[0] === 0xFF && bytes[1] === 0xFE) return new TextDecoder('utf-16le').decode(bytes);    // EasyEDA
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes);
  } catch (e) {
    return new TextDecoder('windows-1252').decode(bytes);
  }
}

// Comma, semicolon (Excel in many countries) or tab: whichever the first line uses most.
export function delimiter(text) {
  const n = { ',': 0, ';': 0, '\t': 0 };
  let quoted = false;
  for (const ch of text.replace(/^[\r\n]+/, '')) {
    if (ch === '"') quoted = !quoted;
    else if (quoted) continue;
    else if (ch === '\n') break;
    else if (ch in n) n[ch]++;
  }
  if (n['\t'] > 0 && n['\t'] >= n[';'] && n['\t'] >= n[',']) return '\t';
  return n[';'] > 0 && n[';'] >= n[','] ? ';' : ',';
}

// Rows of { cells, line }, without the empty ones. line is the line number in the file.
export function split(text, separator) {
  const rows = [];
  let row = [], cell = '', quoted = false, line = 1, start = 1;
  for (let i = 0; i <= text.length; i++) {
    const ch = i < text.length ? text[i] : '\n';
    if (i === text.length && quoted) throw new Error('CSV line ' + start + ' has a quote that is never closed.');
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') {
        cell += '"';
        i++;
      } else if (ch === '"') quoted = false;
      else if (ch === '\n') {
        cell += ' ';
        line++;
      } else if (ch !== '\r') cell += ch;
    } else if (ch === '"' && cell.trim() === '') {
      cell = '';
      quoted = true;
    } else if (ch === separator) {
      row.push(cell);
      cell = '';
    } else if (ch === '\n') {
      row.push(cell);
      cell = '';
      if (row.some(c => c.trim() !== '')) rows.push({ cells: row, line: start });
      row = [];
      line++;
      start = line;
    } else if (ch !== '\r') cell += ch;
  }
  return rows;
}

const key = s => s.trim().toLowerCase().replace(/[ _%]|\(mm\)/g, '').replace(/mm/g, '');

function number(s, standard, [min, max], what) {
  if (!s) return standard;
  const t = s.replace(/[% ]+$/, ''), n = Number(t);
  if (!/^[+-]?\d+$/.test(t) || n < min || n > max) throw new Error(what + ' must be a whole number from ' + min + ' to ' + max + ', not "' + s + '".');
  return n;
}

function yesNo(s, where) {
  const t = (s || '').toLowerCase();
  if (['', '1', 'yes', 'y', 'true', 'x', 'bold'].includes(t)) return true;
  if (['0', 'no', 'n', 'false'].includes(t)) return false;
  throw new Error(where + 'bold must be yes or no, not "' + s + '".');
}

// Returns { labels, ignored }: ignored has the headings that are not used.
export function parseLabels(text) {
  const rows = split(text, delimiter(text)), labels = [], ignored = [];
  if (rows.length === 0) return { labels, ignored };

  // Without a heading row the columns are taken in the standard order.
  const heading = rows[0].cells;
  let map = heading.map(h => COLUMNS.indexOf(key(h)));
  if (map.every(c => c < 0)) map = null;
  else {
    if (!map.some(c => c >= 0 && c <= 2)) throw new Error('The CSV has no line1, line2 or line3 column.');
    heading.forEach((h, i) => {
      if (map[i] < 0 && h.trim() !== '') ignored.push(h.trim());
    });
  }

  for (const { cells, line } of map ? rows.slice(1) : rows) {
    const v = {}, where = 'CSV line ' + line + ': ';
    cells.forEach((text, i) => {
      const cell = text.trim(), c = map ? (i < map.length ? map[i] : -1) : i;
      if (c >= 0 && c < COLUMNS.length) v[COLUMNS[c]] = cell;
      else if (cell !== '' && (!map || i >= map.length))
        throw new Error('CSV line ' + line + ' has too many columns. Put quotes around text that contains the separator.');
    });
    const label = newLabel({ line1: v.line1 || '', line2: v.line2 || '', line3: v.line3 || '' });
    if (isEmpty(label)) continue;
    label.size = number(v.size, 100, LIMITS.size, where + 'size');
    label.bold = yesNo(v.bold, where);
    label.font = v.font || '';
    label.length = number(v.length, 0, LIMITS.length, where + 'length');
    label.copies = number(v.copies, 1, LIMITS.copies, where + 'copies');
    labels.push(label);
  }
  return { labels, ignored };
}

export function writeLabels(labels) {
  const quote = s => /[,;\t"\r\n]/.test(s) ? '"' + s.replaceAll('"', '""') + '"' : s;
  const rows = labels.map(l => [l.line1, l.line2, l.line3, l.size, l.bold ? 'yes' : 'no', l.font, l.length, l.copies]);
  return [COLUMNS, ...rows].map(r => r.map(c => quote(String(c))).join(',') + '\r\n').join('');
}
