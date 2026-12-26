// The page: label list, BOM import, preview, connection and printing.
import {Bom} from './bom.js';
import {decode, parseLabels, writeLabels} from './csv.js';
import * as L from './labels.js';
import {LOCKED_TEXT, Printer, SERIAL_PORT_SERVICE} from './printer.js';
import {draw, hasFont, installedFonts} from './render.js';
import {VERSION} from './version.js';

const $ = id => document.getElementById(id);
const COLUMNS = [
  { name: 'line1', title: 'Line 1' }, { name: 'line2', title: 'Line 2' }, { name: 'line3', title: 'Line 3' }, { name: 'size', title: 'Size %' },
  { name: 'bold', title: 'Bold' }, { name: 'font', title: 'Font' }, { name: 'length', title: 'Length mm' }, { name: 'copies', title: 'Copies' }
];
const fonts = installedFonts();
const EXAMPLE = L.newLabel({ line1: 'Hello', font: fonts[0] });

let labels = [];                                       // the list, as shown in the table
let strip = { drawn: [], row: [], at: [], total: 0 };    // in print order, copies repeated; row = index in labels
let cache = new Map();
let problem = null;    // why the list cannot be printed, or null
let port = null;       // the printer this page may use, or null
let printer = null;    // the open connection, or null
let busy = null;       // 'Connecting...' and so on, or null
let printing = false;

function element(tag, properties = {}, ...children) {
  const e = Object.assign(document.createElement(tag), properties);
  e.append(...children);
  return e;
}

function say(text, isProblem = false) {
  $('status').textContent = text;
  $('status').className = isProblem ? 'problem' : '';
}

// Asks a yes/no question. Cancel, Escape and Enter mean no.
function ask(text, yes) {
  $('ask-text').textContent = text;
  $('ask-yes').textContent = yes;
  $('ask').returnValue = '';
  $('ask').showModal();
  return new Promise(done => $('ask').addEventListener('close', () => done($('ask').returnValue === 'ok'), { once: true }));
}

// ---- settings, kept in this browser ----

const store = {
  get(name) {
    try {
      return JSON.parse(localStorage.getItem(name));
    } catch (e) {
      return null;
    }
  },
  set(name, value) {
    try {
      localStorage.setItem(name, JSON.stringify(value));
    } catch (e) {
      // Private windows can refuse this. The page works without it.
    }
  },
};
const gap = () => $('gap').validity.valid && $('gap').value !== '' ? $('gap').valueAsNumber : null;
const cut = () => Number($('cut').value);

// ---- label list ----

function inputFor(label, { name, title }) {
  const change = value => {
    label[name] = value;
    update();
  };
  if (name === 'bold') {
    const box = element('input', { type: 'checkbox', checked: label.bold, title });
    box.onchange = () => change(box.checked);
    return box;
  }
  if (name === 'font') {
    const names = fonts.includes(label.font) ? fonts : [label.font, ...fonts];
    const list = element('select', { title }, ...names.map(f => element('option', { textContent: f })));
    list.value = label.font;
    list.onchange = () => change(list.value);
    return list;
  }
  const limits = L.LIMITS[name];
  if (!limits) {
    const text = element('input', { type: 'text', value: label[name], title, autocomplete: 'off', spellcheck: false });
    text.oninput = () => change(text.value);
    return text;
  }
  const number = element('input', { type: 'number', min: limits[0], max: limits[1], step: 1, required: true, value: label[name], title });
  number.oninput = () => number.validity.valid ? change(number.valueAsNumber) : update();
  return number;
}

function showLabels() {
  const rows = labels.map((label, i) => {
    const cells = COLUMNS.map(c => {
      const control = inputFor(label, c), cell = element('td', { className: c.name.startsWith('line') ? 'text' : c.name }, control);
      control.setAttribute('aria-label', c.title + ', label ' + (i + 1));
      if (c.name.startsWith('line')) control.placeholder = i === 0 ? c.title : '';
      cell.dataset.label = c.title;
      return cell;
    });
    const button = (text, work) => {
      const b = element('button', { type: 'button', textContent: text });
      b.setAttribute('aria-label', text + ' label ' + (i + 1));
      b.onclick = work;
      return b;
    };
    const duplicate = button('Duplicate', () => {
      labels.splice(i + 1, 0, {...label });
      showLabels();
    });
    const remove = button('Remove', () => {
      labels.splice(i, 1);
      showLabels();
    });
    const row = element('tr', {}, ...cells, element('td', { className: 'actions' }, duplicate, remove));
    row.addEventListener('focusin', () => showInPreview(i));
    return row;
  });
  $('labels').tBodies[0].replaceChildren(...rows);
  $('empty').hidden = labels.length > 0;
  update();
}

// Adds labels to the list. The untouched example is replaced. Returns a note about fonts that are not installed.
function addLabels(list) {
  const missing = new Set();
  for (const label of list) {
    if (label.font && !fonts.includes(label.font) && !hasFont(label.font)) {
      missing.add(label.font);
      label.font = '';
    }
    label.font ||= fonts[0];
  }
  if (labels.length === 1 && L.labelKey(labels[0]) === L.labelKey(EXAMPLE)) labels = [];
  labels.push(...list);
  showLabels();
  return missing.size > 0 ? ' Not installed, so ' + fonts[0] + ' is used instead: ' + [...missing].join(', ') + '.' : '';
}

const count = n => n + (n === 1 ? ' label' : ' labels');

async function openFile(input, work) {
  const file = input.files[0];
  input.value = '';    // so that the same file can be opened again
  if (!file) return;
  try {
    await work(decode(new Uint8Array(await file.arrayBuffer())));
  } catch (e) {
    say('Nothing was imported. ' + e.message, true);
  }
}

async function openLabels(text) {
  if (Bom.looksLikeBom(text)) return importBom(text);
  const { labels: list, ignored } = parseLabels(text);
  if (list.length === 0) throw new Error('The file contains no labels.');
  const note = addLabels(list);
  say('Opened ' + count(list.length) + '. ' + summary() + note + (ignored.length > 0 ? ' Ignored columns: ' + ignored.join(', ') + '.' : ''));
}

function saveLabels() {
  const url = URL.createObjectURL(new Blob(['\uFEFF' + writeLabels(labels.filter(l => !L.isEmpty(l)))], { type: 'text/csv' }));
  element('a', { href: url, download: 'labels.csv' }).click();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}

// ---- BOM import ----

async function importBom(text) {
  const bom = new Bom(text);
  if (bom.rows.length === 0) throw new Error('The file contains no parts.');
  const fields = bom.fields(), selects = [0, 1, 2].map(i => $('field' + i)), boxes = [];
  $('bom-info').textContent = bom.format + ', ' + bom.rows.length + (bom.rows.length === 1 ? ' row' : ' rows') +
      '. Choose what to print on each line. You can still edit every label afterwards.';
  selects.forEach((s, i) => {
    s.replaceChildren(...fields.map((f, n) => element('option', { textContent: f.name, value: n })));
    s.value = bom.suggested(i);
  });
  $('merge').checked = true;
  const rows = bom.rows.map((r, i) => {
    const why = bom.skipReason(r), parts = bom.designators(r);
    boxes[i] = element('input', { type: 'checkbox', checked: why === '' });
    boxes[i].setAttribute('aria-label', 'Import ' + (parts || 'row ' + (i + 1)));
    return element('tr', {}, element('td', {}, boxes[i]), ...[parts, '', '', '', why].map(t => element('td', { textContent: t })));
  });
  $('parts').tBodies[0].replaceChildren(...rows);
  const chosen = () =>
      bom.labels({ picked: boxes.map(b => b.checked), fields: selects.map(s => Number(s.value)), merge: $('merge').checked, existing: labels });
  const show = () => {
    rows.forEach((row, i) => {
      selects.forEach((s, n) => row.cells[2 + n].textContent = fields[s.value].get(bom.rows[i]));
      row.className = boxes[i].checked ? '' : 'off';
    });
    const n = chosen().length;
    $('bom-ok').textContent = 'Import ' + count(n);
    $('bom-ok').disabled = n === 0;
  };
  $('bom').onchange = show;
  show();
  $('bom').returnValue = '';
  $('bom').showModal();
  await new Promise(done => $('bom').addEventListener('close', done, { once: true }));
  if ($('bom').returnValue !== 'ok') return;
  const list = chosen();
  addLabels(list);
  say('Imported ' + count(list.length) + '. ' + summary());
}

// ---- preview ----

function summary() {
  if (strip.drawn.length === 0) return 'No labels';
  const text = count(strip.drawn.length) + ', ' + L.tapeCm(strip.total).toFixed(1) + ' cm, plus about ' + L.BLANK_ENDS_CM + ' cm of blank ends';
  return Printer.printingAllowed ? text : text + '. ' + LOCKED_TEXT;
}

function update() {
  const next = new Map(), drawn = [], row = [];
  labels.forEach((label, i) => {
    if (L.isEmpty(label)) return;
    const key = L.labelKey(label);
    if (!next.has(key)) next.set(key, cache.get(key) || draw(label));
    for (let n = 0; n < label.copies; n++) {
      drawn.push(next.get(key));
      row.push(i);
    }
  });
  cache = next;
  strip = { drawn, row, ...L.offsets(drawn, gap() ?? 0, cut()) };

  const wrong = document.querySelector('#labels input:invalid, #gap:invalid') || (gap() === null ? $('gap') : null);
  if (wrong) problem = (wrong.id === 'gap' ? 'Space between labels' : wrong.title) + ' must be a whole number from ' + wrong.min + ' to ' + wrong.max + '.';
  else if (strip.total > L.MAX_ROWS - 10) problem = 'Too long: the limit is 7.9 m per print. ' + summary();
  else problem = null;
  say(problem || summary(), problem !== null);
  $('print').disabled = !Printer.printingAllowed || busy !== null || problem !== null || drawn.length === 0;
  $('save').disabled = $('clear').disabled = labels.every(L.isEmpty) && labels.length < 2;
  showFit();
  if (!wrong) {
    store.set('labels', labels);
    store.set('settings', { gap: gap(), cut: cut(), boxes: $('boxes').checked });
  }
  requestAnimationFrame(paint);
}

const ZOOM = 2, EDGE = 8;    // screen pixels per dot, and around the strip
const BOX_ZOOM = 1, BOX_GAP = 14, CAPTION = 20;    // the same for labels on boxes, the space between boxes, and the height of the text below

function showFit() {
  const on = $('boxes').checked, all = strip.drawn.length, wide = strip.drawn.filter(l => !L.fitsBox(l, gap() ?? 0)).length;
  $('preview').classList.toggle('boxes', on);
  $('preview').setAttribute('aria-label', on ? 'Preview of the labels on SMD boxes' : 'Preview of the strip');
  $('fit').hidden = !on || all === 0;
  $('fit').className = wide > 0 ? 'problem' : '';
  if (wide === 0) $('fit').textContent = all === 1 ? 'The label fits' : 'All ' + all + ' labels fit';
  else $('fit').textContent = wide + ' of ' + count(all) + (wide === 1 ? ' is' : ' are') + ' wider than ' + L.BOX_MM.width + ' mm';
}

// Where each label is in the preview with boxes. A label that is too wide gets more room.
function boxPlaces() {
  const mm = L.DOTS_PER_MM * BOX_ZOOM, box = L.BOX_MM.width * mm, places = [];
  let x = EDGE;
  for (const label of strip.drawn) {
    const width = L.cutWidth(label, gap() ?? 0) * mm, slot = Math.max(box, width);
    places.push({ x, slot, width });
    x += slot + BOX_GAP;
  }
  return { places, total: x - BOX_GAP + EDGE };
}

// The label as a canvas with one pixel per dot, made once.
function picture(label) {
  if (label.canvas) return label.canvas;
  const image = new ImageData(label.width, L.HEAD);
  label.dots.forEach((dot, i) => image.data.set(dot ? [0, 0, 0, 255] : [255, 255, 255, 255], i * 4));
  label.canvas = element('canvas', { width: label.width, height: L.HEAD });
  label.canvas.getContext('2d').putImageData(image, 0, 0);
  return label.canvas;
}

function paint() {
  const box = $('preview'), canvas = box.querySelector('canvas'), g = canvas.getContext('2d');
  const boxes = $('boxes').checked ? boxPlaces() : null;
  $('length').style.width = (boxes ? boxes.total : strip.total * ZOOM + 2 * EDGE) + 'px';
  const width = box.clientWidth, sharp = devicePixelRatio || 1, x0 = EDGE - box.scrollLeft;
  const height = boxes ? L.BOX_MM.height * L.DOTS_PER_MM * BOX_ZOOM + CAPTION + 2 * EDGE : L.HEAD * ZOOM + 2 * EDGE;
  canvas.style.width = width + 'px';
  canvas.style.height = height + 'px';
  canvas.width = Math.round(width * sharp);
  canvas.height = Math.round(height * sharp);
  g.scale(sharp, sharp);
  if (boxes) return paintBoxes(g, boxes.places, width, box.scrollLeft);
  g.imageSmoothingEnabled = false;
  strip.drawn.forEach((label, i) => {
    const x = x0 + strip.at[i] * ZOOM;
    if (x > width || x + label.width * ZOOM < 0) return;
    g.drawImage(picture(label), x, EDGE, label.width * ZOOM, L.HEAD * ZOOM);
  });
  g.fillStyle = getComputedStyle(document.body).color;
  for (const row of L.cutRows(strip.drawn, gap() ?? 0, cut()))
    for (let y = 0; y < L.HEAD; y += 8) g.fillRect(x0 + row * ZOOM, EDGE + y * ZOOM, ZOOM, 4 * ZOOM);
}

// Every label on the lid of its own box, cut out of the tape. Red when it is too wide.
function paintBoxes(g, places, visible, scrolled) {
  const mm = L.DOTS_PER_MM * BOX_ZOOM, w = L.BOX_MM.width * mm, h = L.BOX_MM.height * mm, tape = L.TAPE_MM * mm;
  const style = getComputedStyle($('preview')), text = style.color, bad = getComputedStyle($('fit')).color;
  g.textAlign = 'center';
  g.font = '600 13px ' + style.fontFamily;
  strip.drawn.forEach((label, i) => {
    const place = places[i], middle = place.x + place.slot / 2 - scrolled, fits = L.fitsBox(label, gap() ?? 0);
    if (middle - place.slot > visible || middle + place.slot < 0) return;
    g.fillStyle = '#2c5a45';
    g.fillRect(middle - w / 2, EDGE, w, h);
    g.fillStyle = '#fff';
    g.fillRect(middle - place.width / 2, EDGE + (h - tape) / 2, place.width, tape);
    g.drawImage(picture(label), middle - label.width * BOX_ZOOM / 2, EDGE + (h - L.HEAD * BOX_ZOOM) / 2, label.width * BOX_ZOOM, L.HEAD * BOX_ZOOM);
    g.strokeStyle = fits ? '#7fc4a0' : bad;
    g.lineWidth = 2;
    g.strokeRect(middle - w / 2, EDGE, w, h);
    g.fillStyle = fits ? text : bad;
    g.fillText(L.cutWidth(label, gap() ?? 0).toFixed(1) + ' mm' + (fits ? '' : ', too wide'), middle, EDGE + h + CAPTION - 4);
  });
}

function showInPreview(row) {
  const i = strip.row.indexOf(row);
  if (i >= 0) $('preview').scrollTo({ left: $('boxes').checked ? boxPlaces().places[i].x - 40 : strip.at[i] * ZOOM - 40 });
}

// ---- connection ----

const supported = 'serial' in navigator;

function showConnection(message, isProblem = false) {
  const state = $('connection');
  const idle = supported ? 'Not connected' : 'This browser cannot connect to the printer. Use Chrome or Edge on a computer, or Chrome on Android.';
  if (busy) state.textContent = busy;
  else state.textContent = printer ? 'Connected, battery ' + printer.battery + '%' : message || idle;
  state.className = busy ? 'busy' : printer ? 'connected' : isProblem || !supported ? 'problem' : '';
  $('connect').textContent = printer ? 'Disconnect' : 'Connect';
  $('connect').disabled = !supported || busy !== null;
  $('other').hidden = !port || printer !== null;
  $('other').disabled = busy !== null;
}

// Runs slow work with the buttons off.
async function work(what, job) {
  busy = what;
  $('print').disabled = true;
  showConnection();
  try {
    return await job();
  } finally {
    busy = null;
    update();
    showConnection();
  }
}

async function pickPrinter() {
  let picked;
  try {
    picked = await navigator.serial.requestPort({ filters: [{ bluetoothServiceClassId: SERIAL_PORT_SERVICE }] });
  } catch (e) {
    if (e.name !== 'NotFoundError') throw e;
    showConnection('No printer picked. Is it paired in your Bluetooth settings?');
    return false;
  }
  if (picked !== port) store.set('isP3100D', false);
  port = picked;
  // Remember only this printer.
  for (const old of await navigator.serial.getPorts())
    if (old !== port && old.getInfo().bluetoothServiceClassId !== undefined) await old.forget();
  return true;
}

// Returns true when connected.
async function connect(pick) {
  try {
    if ((pick || !port) && !await pickPrinter()) return false;
    printer = await work('Connecting...', () => Printer.connect(port, () => {
      printer = null;
      showConnection('The printer disconnected', true);
    }));
    showConnection();
    return true;
  } catch (e) {
    showConnection(e.message, true);
    return false;
  }
}

async function disconnect() {
  const old = printer;
  printer = null;
  await work('Disconnecting...', () => old.close());
  showConnection('Disconnected');
}

async function findRememberedPrinter() {
  if (!supported) return;
  const known = (await navigator.serial.getPorts()).filter(p => p.getInfo().bluetoothServiceClassId !== undefined);
  // The answer can be slow. Something newer may already be shown then.
  if (known.length !== 1 || port || busy !== null) return;
  port = known[0];
  showConnection();
}

// ---- printing ----

async function print() {
  if (busy !== null || problem !== null || strip.drawn.length === 0) return;
  if (!port) return say('Click Connect and pick your printer first.', true);
  // The browser does not tell a page which model it is connected to.
  if (!store.get('isP3100D')) {
    const model = 'Is your printer a Phomemo P3100D with 12 mm continuous tape?\n\n' +
        'This page has only been tested with that model. Others could feed tape until you remove the batteries.';
    if (!await ask(model, 'Yes, it is a P3100D')) return say('Not printed');
    store.set('isP3100D', true);
  }
  const question = L.printQuestion(strip.drawn.length, strip.total);
  if (question && !await ask(question, 'Print')) return say('Not printed');
  if (busy !== null) return;
  const data = L.buildStrip(strip.drawn, gap(), cut());
  if (!printer && !await connect(false)) return say('Not printed: ' + $('connection').textContent, true);
  let error = null;
  printing = true;
  try {
    await work('Printing...', () => printer.print(data));
  } catch (e) {
    error = e;
  }
  printing = false;
  say(error ? error.message : 'Printed', error !== null);
}

// ---- start ----

$('import-bom').onclick = () => $('bom-file').click();
$('open').onclick = () => $('labels-file').click();
$('bom-file').onchange = () => openFile($('bom-file'), importBom);
$('labels-file').onchange = () => openFile($('labels-file'), openLabels);
$('save').onclick = saveLabels;
$('add').onclick = () => {
  // New labels take the look of the last one.
  const last = labels.at(-1) || EXAMPLE;
  labels.push({...last, line1: '', line2: '', line3: '', copies: 1 });
  showLabels();
  $('labels').tBodies[0].lastElementChild.querySelector('input').focus();
};
$('clear').onclick = async () => {
  if (labels.length > 1 && !await ask('Remove all labels from the list?', 'Remove all')) return;
  labels = [];
  showLabels();
};
$('gap').oninput = $('cut').onchange = $('boxes').onchange = update;
$('preview').onscroll = () => requestAnimationFrame(paint);
new ResizeObserver(() => requestAnimationFrame(paint)).observe($('preview'));
matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => requestAnimationFrame(paint));
$('connect').onclick = () => printer ? disconnect() : connect(false);
$('other').onclick = () => connect(true);
$('print').onclick = print;
addEventListener('beforeunload', e => {
  // Stopping in the middle of a job could leave the printer waiting or feeding.
  if (printing) e.preventDefault();
});

const settings = store.get('settings');
if (settings) {
  $('gap').value = settings.gap ?? 2;
  $('cut').value = settings.cut ?? L.CUT.between;
  $('boxes').checked = settings.boxes === true;
}
$('help').open = store.get('labels') === null;
$('version').textContent = VERSION && 'Version ' + VERSION;
const saved = store.get('labels');
addLabels(Array.isArray(saved) ? saved.map(l => L.newLabel(l)) : [{...EXAMPLE }]);
showConnection();
findRememberedPrinter();
