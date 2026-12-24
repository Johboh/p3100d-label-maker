// What is sent to the printer must equal the recordings of the phone app. These tests never contact a printer.
import assert from 'node:assert/strict';
import {readdirSync, readFileSync} from 'node:fs';
import test, {describe} from 'node:test';

import {buildJob, checkJob, hello, Printer} from '../js/printer.js';

import {FakePort, hex, HELLO_BYTES} from './fake-port.js';

const folder = new URL('../../tests/recordings/', import.meta.url);
const STATUS = '1f11081f1111';    // battery and tape, asked before every print
const small = new Uint8Array(80);
const noLoss = () => assert.fail('the connection was lost');

test('connection commands equal the recording', () => {
  const sent = hex(hello(new Date(2026, 11, 23, 9, 18, 25)).flat());
  assert.equal(sent, '1f11381f11071f11091f11081f110e1f11631f115e1f11561f11511b4e1c021a0c170912191f11121f1111');
});

test('jobs that are not valid are refused', () => {
  const job = buildJob(new Uint8Array(8 * 300));
  assert.deepEqual([job[23], job[24]], [300 % 256, 1]);
  assert.throws(() => buildJob(new Uint8Array(0)), /nothing was sent/);
  assert.throws(() => buildJob(new Uint8Array(12)), /nothing was sent/);
  assert.throws(() => buildJob(new Uint8Array(8 * 56001)), /nothing was sent/);
  assert.throws(() => checkJob(job.slice(0, -8)), /nothing was sent/);
  for (const i of [12, 21, 23, job.length - 1]) {    // tape type, width, row count, feed
    const bad = job.slice();
    bad[i]++;
    assert.throws(() => checkJob(bad), /nothing was sent/, 'byte ' + i);
  }
});

describe('with a simulated printer', { concurrency: true }, () => {
  Printer.printingAllowed = true;

  for (const name of readdirSync(folder))
    test('connect, print and disconnect: ' + name, async () => {
      const recorded = readFileSync(new URL(name, folder)), image = recorded.subarray(25, -12);
      assert.equal(hex(buildJob(image)), hex(recorded));
      const port = new FakePort(), printer = await Printer.connect(port, noLoss);
      await printer.print(image);
      await printer.close();
      assert.equal(hex(port.sent.slice(HELLO_BYTES)), STATUS + hex(recorded));
      assert.deepEqual([port.opened, port.closed], [1, true]);
    });

  test('a long job arrives complete, once', async () => {
    const port = new FakePort(), printer = await Printer.connect(port, noLoss);
    const strip = Uint8Array.from({ length: 8 * 3000 }, (_, i) => i * 7);
    await printer.print(strip);
    assert.equal(hex(port.sent.slice(HELLO_BYTES)), STATUS + hex(buildJob(strip)));
    await printer.close();
  });

  test('nothing is printed without tape', async () => {
    const port = new FakePort({ tape: 0x88 }), printer = await Printer.connect(port, noLoss);
    await assert.rejects(printer.print(small), /no tape/);
    assert.equal(hex(port.sent.slice(HELLO_BYTES)), STATUS);
    await printer.close();
  });

  test('a cancelled job is reported', async () => {
    const printer = await Printer.connect(new FakePort({ cancels: true }), noLoss);
    await assert.rejects(printer.print(small), /cancelled/);
    await printer.close();
  });

  test('a lost connection is reported', async () => {
    let lost = 0;
    const printer = await Printer.connect(new FakePort({ loseWhilePrinting: true }), () => lost++);
    await assert.rejects(printer.print(small), /lost.*switch the printer off/);
    await new Promise(done => setTimeout(done, 50));
    assert.equal(lost, 1);
  });

  test('no confirmation is reported', async () => {
    const printer = await Printer.connect(new FakePort({ confirms: false }), noLoss);
    await assert.rejects(printer.print(small), /NO CONFIRMATION/);
    await printer.close();
  });

  test('connecting is tried again right after a disconnect', async () => {
    const port = new FakePort({ refuse: 2 }), printer = await Printer.connect(port, noLoss);
    assert.deepEqual([port.opened, printer.battery], [1, 90]);
    await printer.close();
  });

  test('a printer that does not answer', async () => {
    const port = new FakePort({ answers: false });
    await assert.rejects(Printer.connect(port, noLoss), /does not answer as expected/);
    assert.ok(port.closed);
    await assert.rejects(Printer.connect(new FakePort({ refuse: 99 }), noLoss), /switched on/);
  });
});
