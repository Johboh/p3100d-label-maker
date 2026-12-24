// Reads bills of materials from KiCad, JLCPCB, PCBWay, DigiKey and similar CSV files. The same rules as in Bom.cs.
import {delimiter, split} from './csv.js';
import {isEmpty, labelText, newLabel} from './labels.js';

// Headings used for the same thing by different programs, in order of preference. Only letters, digits and # count.
const HEADINGS = {
  designator: ['designator', 'designators', 'reference', 'references', 'ref', 'refs', 'refdes', 'referencedesignator', 'customerreference'],
  value: ['value', 'val', 'comment', 'designation'],
  footprint: ['footprint', 'package', 'packagefootprint', 'footprintpackage', 'packagecase', 'case'],
  description: ['description', 'desc', 'descriptionvalue'],
  mpn: [
    'mpn', 'manufacturerpartnumber', 'manufacturerpart#', 'manufacturerpart', 'mfgpart#', 'mfgpartnumber', 'mfrpart#', 'mfrpartnumber', 'mfrpart', 'partnumber'
  ],
  supplier: [
    'lcscpart#', 'lcscpartnumber', 'lcscpart', 'lcsc#', 'lcsc', 'jlcpcbpart#', 'jlcpcbpart', 'jlcpart#', 'supplierpart', 'supplierandref', 'digikeypart#',
    'mouserpart#'
  ],
  quantity: ['quantity', 'qty', 'qnty', 'quantityperpcb'],
  dnp: ['dnp', 'dni', 'dnf', 'donotpopulate'],
  exclude: ['excludefrombom'],
  type: ['type', 'mountingtype', 'mounttype'],
};

const key = s => s.toLowerCase().replace(/[^a-z0-9#]/g, '');
const first = (text, regex) => (text.match(regex) || [''])[0];

function findRoles(cells) {
  const keys = cells.map(key), found = {};
  for (const [role, names] of Object.entries(HEADINGS)) {
    const name = names.find(n => keys.includes(n));
    if (name) found[role] = keys.indexOf(name);
  }
  return found;
}

// "RES 4.7K OHM 1%" -> "4.7k", "10uF 10V X5R" -> "10µF"
export function valueFrom(description) {
  const m = description.match(/(?<![\p{L}\p{N}_.])(\d+(?:\.\d+)?)\s*([pnu\u00B5\u03BCmk]?)\s*(ohms?|\u03A9|F|H|Hz)(?![\p{L}\p{N}_])/iu);
  if (!m) return '';
  const [, number, prefix, name] = m, unit = name.toUpperCase();
  if (unit === 'HZ') return number + prefix + 'Hz';
  if (unit === 'F' || unit === 'H') return number + prefix.toLowerCase().replace(/[u\u03BC]/, '\u00B5') + unit;
  return number + (prefix === '' ? 'R' : prefix === 'K' ? 'k' : prefix);
}

// Whole words, up to about what fits on a small box.
function shorten(s) {
  const max = 16;
  if (s.length <= max) return s;
  let t = '';
  for (const word of s.split(' ')) {
    if (t !== '' && t.length + 1 + word.length > max) break;
    t = (t + ' ' + word).trim();
  }
  return t.replace(/[,;:& ]+$/, '');
}

// "Capacitor_SMD:C_0603_1608Metric" -> "0603", "WSON-10-1EP_2.5x2.5mm_P0.5mm" -> "WSON-10"
export function shortPackage(footprint) {
  const f = footprint.slice(footprint.indexOf(':') + 1).trim();
  let m = f.match(/^(?:[A-Za-z]+_)*(\d{4,5})(?:_\d{4,5}Metric.*)?$/) || f.match(/^Crystal_SMD_(\d{4})-/);
  if (m) return m[1];
  m = f.match(/^[A-Z]*(SOT|SOP|SOIC|SO|SON|SOD|QFN|DFN|QFP|MLF|BGA|CSP|LGA|DPAK|TO|SC|DIP)-?\d+(-\d+(?![\dA-Z]))?/);
  if (m) return m[0];
  const start = f.slice(0, Math.max(0, f.indexOf('_')));
  return /\d/.test(start) ? start : f.replaceAll('_', ' ');
}

export class Bom {
  constructor(text) {
    // The right separator is the one that gives the most known headings. KiCad can write lines above the headings.
    let best = null, bestRow = -1, bestScore = 0;
    for (const separator of [',', ';', '\t']) {
      let rows;
      try {
        rows = split(text, separator).map(r => r.cells);
      } catch (e) {
        continue;
      }
      rows.slice(0, 25).forEach((row, i) => {
        const score = Object.keys(findRoles(row)).length;
        if (score > bestScore) [best, bestRow, bestScore] = [rows, i, score];
      });
    }
    this.roles = {};
    this.format = 'Parts list';
    if (bestScore < 2) {    // no headings, such as a list of part numbers and quantities
      best = split(text, delimiter(text)).map(r => r.cells);
      bestRow = -1;
      this.columns = Array.from({ length: Math.max(0, ...best.map(r => r.length)) }, (_, i) => 'Column ' + (i + 1));
    } else {
      this.columns = best[bestRow];
      this.roles = findRoles(this.columns);
      this.format = this.formatName();
    }
    this.rows = best.slice(bestRow + 1).map(r => this.columns.map((_, c) => (r[c] || '').trim()));
  }

  // True for files that belong in the BOM import, not in the label list.
  static looksLikeBom(text) {
    const b = new Bom(text);
    return b.has('designator') || (b.has('quantity') && b.has('mpn'));
  }

  formatName() {
    const keys = this.columns.map(key), has = (...names) => names.some(n => keys.includes(n));
    if (has('customerreference')) return 'DigiKey BOM';
    if (has('comment') && has('designator')) return 'JLCPCB BOM';
    if (has('designation', 'reference', 'ref', 'refs', 'references')) return 'KiCad BOM';
    if (has('line#', 'mfgpart#')) return 'PCBWay BOM';
    return 'BOM';
  }

  has(role) {
    return role in this.roles;
  }
  cell(row, role) {
    return this.has(role) ? row[this.roles[role]] : '';
  }
  designators(row) {
    return this.cell(row, 'designator');
  }
  // "C1,C16" -> "C"
  prefix(row) {
    return first(this.designators(row), /^[A-Za-z]*/).toUpperCase();
  }

  // What can go on a line: a list of { name, get }.
  fields() {
    const list = [{ name: '(empty)', get: () => '' }];
    if (Object.keys(this.roles).length > 0)
      list.push(
          { name: 'Value or part number', get: r => this.value(r) }, { name: 'Rating or description', get: r => this.rating(r) },
          { name: 'Package', get: r => shortPackage(this.cell(r, 'footprint')) });
    this.columns.forEach((c, i) => {
      if (c.trim() !== '') list.push({ name: 'Column: ' + c.trim(), get: r => r[i] });
    });
    return list;
  }

  // Suggested field (index into fields) for line 0, 1 and 2.
  suggested(line) {
    if (Object.keys(this.roles).length > 0) return line + 1;
    return line === 0 && this.columns.length > 0 ? 1 : 0;
  }

  value(row) {
    let v = this.cell(row, 'value');
    if (v === '' && /^(R|C|L|X|Y|FB|)$/.test(this.prefix(row))) v = valueFrom(this.cell(row, 'description'));
    return v || this.cell(row, 'mpn') || this.cell(row, 'supplier') || this.cell(row, 'description');
  }

  rating(row) {
    const value = this.value(row);
    let d = this.cell(row, 'description'), kind = this.prefix(row);
    if (kind === '' && value.endsWith('F')) kind = 'C';
    if (kind === '' && /^RES\b|\bohm/i.test(d)) kind = 'R';
    if (kind === 'C') {
      const volt = first(d, /(?<![\p{L}\p{N}_.])\d+(\.\d+)?\s?k?V(?![\p{L}\p{N}_])/u).replaceAll(' ', '');
      const type = first(d, /\b(C0G|NP0|X[5-8][RSTP]|Y5V|Z5U)\b/i).toUpperCase();
      if (volt + type !== '') return (volt + ' ' + type).trim();
    }
    if (kind === 'R') {
      const watt = first(d, /(?<![\p{L}\p{N}_.])(\d+\/\d+|\d+(\.\d+)?)\s?m?W(?![\p{L}\p{N}_])/u).replaceAll(' ', '') || first(d, /\d+(\.\d+)?\s?%/);
      if (watt !== '') return watt;
    }
    // "2.2uH Shielded Inductor" already has its value on another line.
    d = d.replace(/^\d+(\.\d+)?\s*[pnu\u00B5\u03BCmkM]?(ohms?|\u03A9|F|H|Hz)(?![\p{L}\p{N}_])[\s,;]*/iu, '') || d;
    if (d !== '' && d !== value) return shorten(d);
    return [this.cell(row, 'mpn'), this.cell(row, 'supplier')].find(other => other !== '' && other !== value) || '';
  }

  // Why a row is left out unless the user ticks it, or ''.
  skipReason(row) {
    const no = /^(0|no|n|false|-|)$/i;
    if (!no.test(this.cell(row, 'dnp'))) return 'not fitted';
    if (!no.test(this.cell(row, 'exclude'))) return 'excluded from BOM';
    const all = this.cell(row, 'footprint') + ' ' + this.cell(row, 'type');
    if (/^(TP|FID|H|MH|LOGO)$/.test(this.prefix(row)) || /TestPoint|MountingHole|Fiducial/i.test(all)) return 'not a part';
    if (/PinHeader|PinSocket|THT|through.?hole/i.test(all)) return 'through-hole';
    return '';
  }

  // The labels to add. picked: true for each row to use. fields: index into fields() for each line.
  // merge: one label for identical parts, also when it is among the existing labels.
  labels({ picked, fields, merge = true, existing = [] } = {}) {
    const list = this.fields(), get = [0, 1, 2].map(i => list[fields ? fields[i] : this.suggested(i)].get);
    const seen = new Set(existing.map(labelText)), result = [];
    this.rows.forEach((row, i) => {
      if (picked ? !picked[i] : this.skipReason(row) !== '') return;
      const label = newLabel({ line1: get[0](row), line2: get[1](row), line3: get[2](row) }), text = labelText(label);
      if (isEmpty(label) || (merge && seen.has(text))) return;
      seen.add(text);
      result.push(label);
    });
    return result;
  }
}
