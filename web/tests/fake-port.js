// A simulated P3100D for the tests. Nothing here contacts a printer.
export const hex = bytes => Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('');
export const HELLO_BYTES = 8 * 3 + 13 + 2 * 3;    // sent right after connecting

// Answers like the real printer. Options change what goes wrong.
export class FakePort {
  constructor(options = {}) {
    this.options = { tape: 0x89, answers: true, confirms: true, refuse: 0, ...options };
    this.sent = [];
    this.opened = 0;
  }
  getInfo() {
    return { bluetoothServiceClassId: 0x1101 };
  }
  async open() {
    if (this.options.refuse-- > 0) throw new DOMException('Failed to open serial port.', 'NetworkError');
    this.opened++;
    this.readable = new ReadableStream({ start: c => this.controller = c });
    this.writable = new WritableStream({ write: bytes => this.write(bytes) });
  }
  async close() {
    if (this.writable.locked || this.readable?.locked) throw new Error('locked');
    this.closed = true;
  }
  say(...bytes) {
    for (const b of bytes) this.controller.enqueue(Uint8Array.of(b));    // worst case: byte by byte
  }
  lose() {
    this.readable = null;
    this.controller.error(new DOMException('The device has been lost.', 'NetworkError'));
  }
  write(bytes) {
    this.sent.push(...bytes);
    if (!this.options.answers) return;
    const command = hex(bytes);
    if (command === '1f1108') this.say(0x1A, 0x04, 90);
    if (command === '1f1111') this.say(0x1A, 0x06, this.options.tape);
    if (command.startsWith('1b40')) this.image = true;
    if (this.image && hex(this.sent.slice(-12)) === '1b6402'.repeat(4)) {
      this.image = false;
      if (this.options.loseWhilePrinting) this.lose();
      else if (this.options.cancels) this.say(0x1A, 0x0B, 0xB8);
      else if (this.options.confirms) this.say(0x1A, 0x0F, 0x0C, 0x1A, 0x0F, 0x0C);
    }
  }
}
