// Uses the real page like a person would, with a simulated printer. Started by run-browser.js, or open browser.html.
import {parseLabels} from '../js/csv.js';
import {dots, HEAD, newLabel} from '../js/labels.js';
import {buildJob} from '../js/printer.js';
import {draw, hasFont, installedFonts} from '../js/render.js';

import {FakePort, hex, HELLO_BYTES} from './fake-port.js';

const frame = document.querySelector('iframe'), out = document.querySelector('pre');
let failures = 0;

function check(name, ok, detail = '') {
  if (!ok) failures++;
  out.textContent += (ok ? 'PASS ' : 'FAIL ') + name + (ok ? '' : '  ' + detail) + '\n';
}
const $ = id => frame.contentDocument.getElementById(id);
const status = () => $('status').textContent;
const rows = () => $('labels').tBodies[0].rows;
async function until(ready, what) {
  for (const end = Date.now() + 15000; Date.now() < end;) {
    if (ready()) return;
    await new Promise(done => setTimeout(done, 20));
  }
  throw new Error('Waited too long for ' + what + '. Status: ' + status() + ' / ' + $('connection').textContent);
}
async function load() {
  await new Promise(done => {
    frame.onload = done;
    frame.src = '../index.html?' + Date.now();
  });
  await until(() => rows().length > 0 && $('connection').textContent !== '', 'the page');
}
async function give(input, name) {
  const files = new DataTransfer();
  files.items.add(new File([await (await fetch('../../examples/' + name)).arrayBuffer()], name));
  $(input).files = files.files;
  $(input).dispatchEvent(new Event('change'));
}
function type(control, value) {
  control.value = value;
  control.dispatchEvent(new Event('input', { bubbles: true }));
  control.dispatchEvent(new Event('change', { bubbles: true }));
}

function drawing() {
  const inked = l => {
    const at = [];
    l.dots.forEach((dot, i) => dot && at.push(Math.floor(i / l.width)));
    return [Math.min(...at), Math.max(...at)];
  };
  const font = installedFonts()[0];
  check('finds missing fonts', !hasFont('No Such Font 123'));
  const three = draw(newLabel({ line1: '100nF', line2: '50V X7R', line3: '0603', font })), [top, bottom] = inked(three);
  check('text fills the printable height', top >= 3 && top <= 6 && bottom >= 58 && bottom <= 61, top + '-' + bottom);
  check('component labels stay under 20 mm', three.width > dots(8) && three.width < dots(20), three.width);
  check('one mm margin at the ends', [...Array(HEAD).keys()].every(y => !three.dots[y * three.width + 2] && !three.dots[(y + 1) * three.width - 3]));
  const half = inked(draw(newLabel({ line1: 'H', size: 50, font })));
  check('size 50 % is half as high', Math.abs(half[1] - half[0] - 28) <= 2, half.join('-'));
  check('fixed length', draw(newLabel({ line1: 'A long text that has to shrink', length: 30, font })).width === dots(30));
}

async function page() {
  localStorage.clear();
  await load();
  const nav = frame.contentWindow.navigator, port = new FakePort(), asked = [];
  let ports = [];
  Object.defineProperty(nav, 'serial', {
    configurable: true,
    value: {
      requestPort: async options => {
        asked.push(options);
        ports = [port];
        return port;
      },
      getPorts: async () => ports,
    }
  });
  check('starts with an example', rows().length === 1 && rows()[0].querySelector('input').value === 'Hello');

  await give('bom-file', 'bom-kicad.csv');
  await until(() => $('bom').open, 'the BOM window');
  check('BOM window suggests labels', $('bom-ok').textContent === 'Import 7 labels' && $('parts').tBodies[0].rows[0].cells[2].textContent === '10uF');
  $('parts').tBodies[0].rows[2].querySelector('input').click();
  check('a row can be ticked', $('bom-ok').textContent === 'Import 8 labels');
  $('parts').tBodies[0].rows[2].querySelector('input').click();
  $('bom-ok').click();
  await until(() => status().startsWith('Imported 7 labels'), 'the import');
  check('the example is replaced', rows().length === 7);

  await give('labels-file', 'components.csv');
  await until(() => rows().length === 31, 'the label list');
  check('opens a label list', status().startsWith('Opened 24 labels. 31 labels, '), status());

  check('boxes are hidden at first', $('fit').hidden && !$('boxes').checked);
  const lengthBefore = status();
  $('boxes').click();
  // 'Temp sensor I2C' from the BOM is 22 mm wide. The others fit.
  check('finds the label that is too wide', !$('fit').hidden && $('fit').textContent === '1 of 31 labels is wider than 21.1 mm', $('fit').textContent);
  type(rows()[0].querySelector('[title="Length mm"]'), '20');
  check('a wide label is counted', $('fit').textContent === '2 of 31 labels are wider than 21.1 mm', $('fit').textContent);
  await new Promise(done => setTimeout(done, 100));
  const pixels = $('preview').querySelector('canvas').getContext('2d').getImageData(0, 0, 400, 150).data;
  check('the boxes are drawn', pixels.some((_, i) => i % 4 === 0 && pixels[i] === 0x2c && pixels[i + 1] === 0x5a && pixels[i + 2] === 0x45));
  const red = frame.contentWindow.getComputedStyle($('fit')).color.match(/\d+/g).map(Number);
  check('a wide label is marked', pixels.some((_, i) => i % 4 === 0 && red.every((v, n) => pixels[i + n] === v)), red.join());
  type(rows()[0].querySelector('[title="Length mm"]'), '0');
  check('boxes do not change the strip', lengthBefore.endsWith(status()), status());
  rows()[20].dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
  check('scrolls to the box of a label', Math.abs($('preview').scrollLeft - 20 * (21.1 * 180 / 25.4 + 14)) < 60, $('preview').scrollLeft);

  type(rows()[0].querySelector('[title="Size %"]'), '500');
  check('refuses a wrong size', /must be a whole number from 20 to 110/.test(status()) && $('print').disabled);
  type(rows()[0].querySelector('[title="Size %"]'), '100');
  type(rows()[0].querySelector('[title="Copies"]'), '3');
  check('copies are counted', status().startsWith('33 labels, '), status());

  // One short label, all the way to the printer.
  $('clear').click();
  await until(() => $('ask').open, 'the question');
  $('ask-yes').click();
  await until(() => rows().length === 0, 'the empty list');
  check('nothing to print', $('print').disabled && !$('empty').hidden);
  $('add').click();
  type(rows()[0].querySelector('input'), '1');
  check('a small label fits', $('fit').textContent === 'The label fits' && $('fit').className === '', $('fit').textContent);
  type(rows()[0].querySelector('input'), '10k');    // one line is drawn large, so this is wider than a box
  type($('cut'), '2');
  if ($('print').disabled) {
    check('printing is locked in this version', status().includes('locked'), status());
    const script = frame.contentDocument.createElement('script');
    Object.assign(script, { type: 'module', src: 'tests/unlock.js' });
    const unlocked = new Promise(done => frame.contentDocument.addEventListener('unlocked', done, { once: true }));
    frame.contentDocument.head.append(script);
    await unlocked;
    type(rows()[0].querySelector('input'), '10k');
  }
  $('print').click();
  await until(() => status().startsWith('Click Connect'), 'the hint');
  $('connect').click();
  await until(() => $('connection').textContent === 'Connected, battery 90%', 'the connection');
  check('only offers Bluetooth serial ports', JSON.stringify(asked) === '[{"filters":[{"bluetoothServiceClassId":4353}]}]');
  $('print').click();
  await until(() => $('ask').open, 'the model question');
  check('asks for the model once', $('ask-text').textContent.includes('P3100D with 12 mm'));
  $('ask-no').click();
  await until(() => status() === 'Not printed', 'the refusal');
  check('No means that nothing is sent', port.sent.length === HELLO_BYTES);
  $('print').click();
  await until(() => $('ask').open, 'the model question');
  $('ask-yes').click();
  await until(() => status() === 'Printed', 'the print');
  const job = port.sent.slice(HELLO_BYTES + 6), image = job.slice(25, -12);
  check('sends one valid job', hex(job) === hex(buildJob(Uint8Array.from(image))));
  check('with a cutting line at both ends', hex(image.slice(0, 8)) === 'f0'.repeat(8) && hex(image.slice(-56, -48)) === 'f0'.repeat(8));

  $('connect').click();
  await until(() => $('connection').textContent === 'Disconnected', 'the disconnect');
  port.options.refuse = 1;
  $('print').click();
  await until(() => status() === 'Printed', 'the second print');
  check('connects again by itself, without questions', asked.length === 1 && $('connection').textContent.startsWith('Connected'));
  check('sends exactly the same again', hex(port.sent.slice(-job.length)) === hex(job));

  type(rows()[0].querySelector('[title="Length mm"]'), '400');
  const before = port.sent.length;
  $('print').click();
  await until(() => $('ask').open, 'the long strip question');
  check('asks before a long strip', $('ask-text').textContent.includes('about 45 cm'), $('ask-text').textContent);
  $('ask-no').click();
  await until(() => status() === 'Not printed', 'the refusal');
  check('and sends nothing after No', port.sent.length === before);
  port.lose();
  await until(() => $('connection').textContent === 'The printer disconnected', 'the lost connection');

  await load();
  check('remembers the list and the settings', rows()[0].querySelector('input').value === '10k' && $('cut').value === '2' && $('boxes').checked);
  localStorage.clear();
}

try {
  drawing();
  await page();
  const { labels } = parseLabels('line1,font\nA,No Such Font 123');
  check('font names are kept until they are shown', labels[0].font === 'No Such Font 123');
} catch (e) {
  check(e.message, false);
}
out.textContent += failures === 0 ? 'All browser tests passed\n' : failures + ' browser tests FAILED\n';
if (location.search.includes('report')) await fetch('/report', { method: 'POST', body: out.textContent });
