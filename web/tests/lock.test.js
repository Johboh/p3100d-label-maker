import assert from 'node:assert/strict';
import test from 'node:test';

import {Printer} from '../js/printer.js';

import {FakePort, HELLO_BYTES} from './fake-port.js';

test('nothing is printed while printing is locked', async () => {
  Printer.printingAllowed = false;
  const port = new FakePort(), printer = await Printer.connect(port, assert.fail);
  await assert.rejects(printer.print(new Uint8Array(80)), /locked/);
  assert.equal(port.sent.length, HELLO_BYTES);
  await printer.close();
});
