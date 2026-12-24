// Talks to the P3100D through Web Serial over Bluetooth. The bytes and their order follow a recording of the Phomemo phone app.
import {MAX_ROWS} from './labels.js';

// SAFETY LOCK. A guessed print command once made this printer feed 77 cm of blank tape until its batteries were removed.
// The commands below printed correctly from Chrome on 2026-12-24. If they are ever changed, set this to false until a short
// print with the new commands has been seen to work.
export const PRINTING_ALLOWED = true;
export const LOCKED_TEXT = 'Printing is locked until the new print commands have been tested.';

export const SERIAL_PORT_SERVICE = 0x1101;

// Everything except the image and its row count is copied from a recording of the phone app. Do not add or change
// commands here without a recording that shows them working on a P3100D.
const JOB_START = [
  0x1B, 0x40,                           // start
  0x1F, 0x11, 0x02, 0x0D,               // darkness
  0x1F, 0x11, 0x37, 0x64,               // heat
  0x1F, 0x11, 0x0B,                     // continuous tape
  0x1F, 0x11, 0x35, 0x00,               // image is not compressed
  0x1D, 0x76, 0x30, 0x00, 0x08, 0x00    // image, 8 bytes per row; the row count follows
];
const JOB_END = [0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02];    // feed to the cutter

export function buildJob(strip) {
  const rows = strip.length / 8, job = Uint8Array.from([...JOB_START, rows & 0xFF, rows >> 8, ...strip, ...JOB_END]);
  checkJob(job);
  return job;
}

// Last check before anything is sent: a wrong size would leave the printer waiting or feeding.
export function checkJob(job) {
  const n = JOB_START.length, rows = job[n] | job[n + 1] << 8, end = job.length - JOB_END.length;
  const ok = JOB_START.every((b, i) => job[i] === b) && rows > 0 && rows <= MAX_ROWS && job.length === n + 2 + rows * 8 + JOB_END.length &&
      JOB_END.every((b, i) => job[end + i] === b);
  if (!ok) throw new Error('Internal error: the print data is not valid, so nothing was sent.');
}

// The phone app sends these after connecting, 0.1 s apart.
export function hello(t) {
  return [
    ...[0x38, 0x07, 0x09, 0x08, 0x0E, 0x63, 0x5E, 0x56].map(c => [0x1F, 0x11, c]),
    [0x1F, 0x11, 0x51, 0x1B, 0x4E, 0x1C, 0x02, t.getFullYear() - 2000, t.getMonth() + 1, t.getDate(), t.getHours(), t.getMinutes(), t.getSeconds()],
    [0x1F, 0x11, 0x12], [0x1F, 0x11, 0x11]
  ];
}

const sleep = ms => new Promise(done => setTimeout(done, ms));

// The value after 1A <code>, or -1.
function reply(bytes, code) {
  for (let i = 0; i + 2 < bytes.length; i++)
    if (bytes[i] === 0x1A && bytes[i + 1] === code) return bytes[i + 2];
  return -1;
}

// An open connection. onLost is called once if the connection ends by itself.
export class Printer {
  static async connect(port, onLost) {
    await openPort(port);
    const p = new Printer(port, onLost);
    try {
      for (const command of hello(new Date())) {
        await p.send(command);
        await sleep(100);
      }
      await p.checkStatus();
      return p;
    } catch (e) {
      await p.close();
      throw e;
    }
  }

  constructor(port, onLost) {
    this.port = port;
    this.onLost = onLost;
    this.battery = 0;
    this.received = [];
    this.wake = () => {};
    this.closing = this.lost = false;
    this.reading = this.readAll();
  }

  async readAll() {
    this.reader = this.port.readable.getReader();
    try {
      for (;;) {
        const { value, done } = await this.reader.read();
        if (done) break;
        this.received.push(...value);
        this.wake();
      }
    } catch (e) {
      // Handled below: the port no longer works.
    }
    this.reader.releaseLock();
    if (this.closing) return;
    this.lost = true;
    this.wake();
    setTimeout(async () => {
      await this.close();
      this.onLost();
    });
  }

  async close() {
    if (this.closing) return;
    this.closing = true;
    try {
      if (!this.lost) await this.reader.cancel();
      await this.reading;
      await this.port.close();
    } catch (e) {
      // Nothing more to do: the printer is already gone.
    }
  }

  async send(bytes) {
    if (this.lost || !this.port.writable) throw new Error('The connection was lost.');
    const writer = this.port.writable.getWriter();
    try {
      for (let n = 0; n < bytes.length; n += 1024) {
        let timer;
        const late = new Promise((_, fail) => timer = setTimeout(() => fail(new Error('The printer stopped accepting data.')), 30000));
        try {
          await Promise.race([writer.write(Uint8Array.from(bytes.slice(n, n + 1024))), late]);
        } finally {
          clearTimeout(timer);
        }
      }
    } finally {
      writer.releaseLock();
    }
  }

  // Forgets old messages, so that they are not taken for an answer to something newer.
  drain() {
    this.received.length = 0;
  }

  // Collects what the printer sends until done(bytes), or until the time runs out.
  async read(ms, done) {
    const got = [], end = Date.now() + ms;
    for (;;) {
      got.push(...this.received.splice(0));
      if (done(got)) return got;
      if (this.lost) throw new Error('The connection was lost.');
      const left = end - Date.now();
      if (left <= 0) return got;
      let timer;
      await new Promise(ready => {
        this.wake = ready;
        timer = setTimeout(ready, left);
      });
      clearTimeout(timer);
      this.wake = () => {};
    }
  }

  async checkStatus() {
    const got = await this.read(2500, b => reply(b, 0x06) >= 0 && reply(b, 0x04) >= 0);
    const tape = reply(got, 0x06), battery = reply(got, 0x04);
    if (tape < 0 || battery < 0) throw new Error('The printer does not answer as expected. Switch it off and on.');
    this.battery = battery;
    return tape;
  }

  // Returns only when the printer confirmed that it finished. sending is called right before the print data is sent.
  async print(strip, sending = () => {}) {
    if (!Printer.printingAllowed) throw new Error(LOCKED_TEXT);
    const job = buildJob(strip);
    this.drain();
    await this.send([0x1F, 0x11, 0x08]);    // battery
    await this.send([0x1F, 0x11, 0x11]);    // tape
    if (await this.checkStatus() === 0x88) throw new Error('The printer reports that it has no tape.');
    this.drain();
    sending();
    const inTime = async work => {
      try {
        return await work;
      } catch (e) {
        throw new Error(e.message + ' If tape is still coming out, switch the printer off now!');
      }
    };
    await inTime(this.send(job));
    // Measured: about 13 ms per row on longer strips, then a second confirmation after the feed.
    const done = b => reply(b, 0x0F) === 0x0C || reply(b, 0x0B) === 0xB8;
    const got = await inTime(this.read(8000 + strip.length / 8 * 20, done));
    if (reply(got, 0x0B) === 0xB8) throw new Error('The printer cancelled the job. Check the tape and the cover.');
    if (reply(got, 0x0F) !== 0x0C) throw new Error('NO CONFIRMATION. If tape is still coming out, switch the printer off now!');
    try {
      await this.read(3000, done);
    } catch (e) {
      // The first confirmation already said that the label is printed.
    }
  }
}
Printer.printingAllowed = PRINTING_ALLOWED;    // the tests use this with a simulated printer

// Right after a disconnect the printer refuses new connections for a moment, so a quick refusal is tried again.
async function openPort(port) {
  const giveUp = Date.now() + 5000;
  for (;;) {
    try {
      await port.open({ baudRate: 115200, bufferSize: 4096 });    // Bluetooth ignores the speed
      return;
    } catch (e) {
      if (e.name === 'InvalidStateError') throw new Error('The printer is already in use by this page. Reload the page.');
      if (Date.now() > giveUp) throw new Error('The printer does not answer. Is it switched on, and not connected to a phone or another program?');
    }
    await sleep(700);
  }
}
