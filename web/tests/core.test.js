// Labels, CSV and BOMs. Run with test.cmd.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import test from 'node:test';

import {Bom, shortPackage, valueFrom} from '../js/bom.js';
import {decode, parseLabels, writeLabels} from '../js/csv.js';
import {buildStrip, CUT, cutRows, cutWidth, dots, fitsBox, HEAD, labelText, MAX_ROWS, newLabel, offsets, printQuestion, toRaster} from '../js/labels.js';

const example = name => decode(readFileSync(new URL('../../examples/' + name, import.meta.url)));
const parse = text => parseLabels(text).labels;
const suggested = (bom, options) => bom.labels(options).map(l => [l.line1, l.line2, l.line3].join('|')).join(' ; ');

// A drawn label with black dots where on(x, y) is true.
function drawn(width, on = () => false) {
  const label = { width, dots: new Uint8Array(width * HEAD) };
  for (let y = 0; y < HEAD; y++)
    for (let x = 0; x < width; x++) label.dots[y * width + x] = on(x, y) ? 1 : 0;
  return label;
}

test('the image is turned the right way', () => {
  const data = toRaster(drawn(3, (x, y) => (x === 0 && y === HEAD - 1) || (x === 2 && y === 0)));
  assert.equal(data[0], 0x80);    // the bottom left dot is first
  assert.equal(data[2 * 8 + 7], 0x01);
  assert.equal(data.reduce((a, b) => a + b), 0x81);
});

test('strip and cutting lines', () => {
  const labels = [drawn(90, () => true), drawn(40, () => true)], gap = dots(10), strip = buildStrip(labels, 10, CUT.none);
  assert.equal(strip.length, (90 + gap + 40 + 6) * 8);
  assert.ok(strip.slice(90 * 8, (90 + gap) * 8).every(b => b === 0), 'blank tape between labels');
  assert.equal(buildStrip(labels, 10, CUT.between)[(90 + gap - Math.floor(gap / 2)) * 8], 0xF0);
  assert.equal(cutRows(labels, 10, CUT.between).length, 1);

  const { at, total } = offsets(labels, 10, CUT.everywhere), cuts = cutRows(labels, 10, CUT.everywhere), all = buildStrip(labels, 10, CUT.everywhere);
  assert.deepEqual([cuts.length, cuts[0], cuts[2]], [3, 0, total - 1]);
  assert.equal(at[0] - cuts[0], at[1] - cuts[1]);
  assert.equal(cuts[1] - at[0] - 90, cuts[2] - at[1] - 40);
  assert.deepEqual([all[cuts[0] * 8], all[cuts[2] * 8 + 7], all.length], [0xF0, 0xF0, (total + 6) * 8]);
  assert.deepEqual([cutRows([labels[0]], 2, CUT.everywhere).length, cutRows([labels[0]], 2, CUT.between).length], [2, 0]);
  assert.deepEqual(cutRows([], 2, CUT.everywhere), []);
  assert.throws(() => buildStrip([drawn(MAX_ROWS)], 0, CUT.none), /7.9 m/);
});

test('labels on SMD boxes', () => {
  const label = width => ({ width, dots: new Uint8Array(width * HEAD) });
  // The width after cutting is the distance between two cutting lines.
  const lines = cutRows([label(100), label(100)], 2, CUT.everywhere);
  assert.equal(cutWidth(label(100), 2), Math.round((lines[1] - lines[0]) / dots(1000) * 10000) / 10);
  assert.ok(fitsBox(label(dots(19)), 2));
  assert.ok(!fitsBox(label(dots(19.5)), 2));
  assert.ok(fitsBox(label(149), 0) && !fitsBox(label(150), 0));    // 21.0 and 21.2 mm
});

test('asks only before a long strip', () => {
  assert.equal(printQuestion(5, dots(200)), null);
  assert.match(printQuestion(20, dots(260)), /about 31 cm/);
});

test('label lists', () => {
  let l = parse('line1;line2;line3;size;bold\r\n0,1 ohm;0603;R1;80%;no\r\n\r\n;;;;\r\n10k;;x\r\n');
  assert.deepEqual(l, [newLabel({ line1: '0,1 ohm', line2: '0603', line3: 'R1', size: 80, bold: false }), newLabel({ line1: '10k', line3: 'x' })]);
  l = parse('a,"b, ""q""",c\na2');
  assert.deepEqual(l.map(labelText), ['a\nb, "q"\nc', 'a2']);
  l = parse('Bold\tLine 2\tLine 1\nfalse\tB\tA');
  assert.deepEqual([l.length, labelText(l[0]), l[0].bold], [1, 'A\nB', false]);
  assert.deepEqual(parseLabels('line1,supplier\nA,X').ignored, ['supplier']);
  assert.equal(parse('line1,Length (mm)\nA,12')[0].length, 12);
  assert.throws(() => parse('line1,size\nA,big'), /^Error: CSV line 2: size/);
  assert.throws(() => parse('line1,size\nA,111'), /20 to 110/);
  assert.throws(() => parse('line1,copies\nA,1.5'), /whole number/);
  assert.throws(() => parse('line1,line2\nA,4,7k'), /too many/);
  assert.throws(() => parse('line1\n"abc'), /never closed/);
  assert.throws(() => parse('line1,bold\nA,maybe'), /yes or no/);
  assert.throws(() => parse('size,bold\n100,yes'), /no line1/);

  l = parse(example('components.csv'));
  assert.deepEqual([l.length, l[13].line1], [24, '10\u00B5F']);
  assert.deepEqual(parse(writeLabels(l)), l);
  const odd = [newLabel({ line1: 'a;b', line2: 'say "hi"', line3: ' x', font: 'Arial', length: 30, copies: 2 })];
  assert.equal(labelText(parse(writeLabels(odd))[0]), 'a;b\nsay "hi"\nx');
});

test('file encodings', () => {
  assert.equal(decode(Uint8Array.of(0xEF, 0xBB, 0xBF, 0x41)), 'A');
  assert.equal(decode(Uint8Array.of(0xFF, 0xFE, 0x41, 0)), 'A');
  assert.equal(decode(Uint8Array.of(0x31, 0xB5, 0x46)), '1\u00B5F');
  assert.throws(() => decode(Uint8Array.of(0x50, 0x4B, 3, 4)), /Excel/);
});

test('BOM formats', () => {
  let b = new Bom(example('bom-kicad.csv'));
  assert.equal(b.format, 'KiCad BOM');
  assert.equal(
      suggested(b),
      '10uF|10V X5R|0603 ; 100nF|50V X7R|0603 ; Red|Red LED|0603 ; 10k|1/10W|0603 ; 330R|1/10W|0603 ; AMS1117-3.3|3.3V 1A LDO|SOT-223-3 ; TMP1075|Temp sensor I2C|VSSOP-8');
  assert.deepEqual(b.rows.map(r => b.skipReason(r)).filter(s => s), ['not fitted', 'excluded from BOM', 'through-hole']);
  b = new Bom(example('bom-jlcpcb.csv'));
  assert.equal(b.format, 'JLCPCB BOM');
  assert.equal(suggested(b), '10uF|C19702|0603 ; 100nF|C14663|0603 ; 10k|C25804|0603 ; 2.2uH|C279871|1008 ; TMP1075|C2864807|VSSOP-8');
  b = new Bom(
      'Line#,Designator,Qty,Manufacturer,Mfg Part #,Description / Value,Package/Footprint,Type\n' +
      '1,C1,1,X,ABC,10uF 10V X5R MLCC,0603,SMD\n2,R1,1,Y,DEF,100kOhm 1% 1/10W Resistor,0603,SMD\n' +
      '3,U1,1,Z,TPS63900DSKR,75nA Buck-Boost,WSON-10 2.5x2.5mm,SMD\n4,J1,1,W,HDR,Header,1x6,Through-Hole');
  assert.equal(b.format, 'PCBWay BOM');
  assert.equal(suggested(b), '10\u00B5F|10V X5R|0603 ; 100k|1/10W|0603 ; TPS63900DSKR|75nA Buck-Boost|WSON-10');
  b = new Bom(
      '"Source:","x.kicad_sch"\n"Date:","today"\n"Tool:","Eeschema"\n"Component Count:","3"\n' +
      'Ref,Qnty,Value,Cmp name,Footprint,Description,Vendor\n"R1, R2",2,4k7,R,Resistor_SMD:R_0402_1005Metric,,');
  assert.deepEqual([b.rows.length, suggested(b)], [1, '4k7||0402']);
  b = new Bom('"Id";"Designator";"Footprint";"Quantity";"Designation";"Supplier and ref";\n1;"C3,C4";"C_0805_2012Metric";2;"1uF";;;');
  assert.deepEqual([b.format, suggested(b)], ['KiCad BOM', '1uF||0805']);
  b = new Bom('Manufacturer Part Number,Quantity,Customer Reference\nTMP1075DGKR,1,U3');
  assert.deepEqual([b.format, suggested(b)], ['DigiKey BOM', 'TMP1075DGKR||']);
  b = new Bom('603-RC0603FR-0710KL,5\n595-TMP1075DGKR,1');
  assert.deepEqual([b.format, suggested(b)], ['Parts list', '603-RC0603FR-0710KL|| ; 595-TMP1075DGKR||']);
  assert.equal(suggested(new Bom('Comment\tDesignator\tFootprint\n10k\tR1\tR0603')), '10k||R0603');
  assert.deepEqual(new Bom('').rows, []);
});

test('BOM texts', () => {
  const values = {
    'RES 4.7K OHM 1% 1/10W 0603': '4.7k',
    'CAP CER 0.1UF 50V X7R 0603': '0.1\u00B5F',
    'RES 1M OHM 1%': '1M',
    'RES 100 OHM 1%': '100R',
    '100 \u03A9 resistor': '100R',
    '32.768kHz crystal': '32.768kHz',
    'Load switch 2A': '',
  };
  for (const [text, value] of Object.entries(values)) assert.equal(valueFrom(text), value, text);
  const packages = {
    'LED_SMD:LED_0603_1608Metric': '0603',
    'L_1008_2520Metric': '1008',
    'SOT-23': 'SOT-23',
    'SOT-23-6': 'SOT-23-6',
    'WSON-10-1EP_2.5x2.5mm_P0.5mm_EP1.2x2mm': 'WSON-10',
    'ESP32-H2-MINI-1': 'ESP32-H2-MINI-1',
    'Crystal_SMD_3215-2Pin_3.2x1.5mm': '3215',
    '0603': '0603',
    '': '',
  };
  for (const [text, value] of Object.entries(packages)) assert.equal(shortPackage(text), value, text);
  assert.equal(suggested(new Bom('Designator,Description,Package,Mfg Part #\nL1,"2.2uH Shielded Inductor, 2A",1008,ABC')), '2.2\u00B5H|Shielded|1008');
});

test('BOM import choices', () => {
  const b = new Bom('Comment,Designator,Footprint\n10k,R1,R_0603_1608Metric\n10k,R9,R_0603_1608Metric\n22k,R2,R_0603_1608Metric');
  assert.equal(suggested(b), '10k||0603 ; 22k||0603');
  assert.equal(suggested(b, { existing: [newLabel({ line1: '22k', line3: '0603' })] }), '10k||0603');
  assert.equal(b.labels({ merge: false }).length, 3);
  assert.equal(suggested(b, { picked: [false, false, true] }), '22k||0603');
  const designator = b.fields().findIndex(f => f.name === 'Column: Designator');
  assert.equal(suggested(b, { fields: [1, designator, 3] }), '10k|R1|0603 ; 10k|R9|0603 ; 22k|R2|0603');
  assert.ok(Bom.looksLikeBom(example('bom-jlcpcb.csv')));
  assert.ok(!Bom.looksLikeBom(example('components.csv')) && !Bom.looksLikeBom('line1,line2\na,b'));
});
