// Opens browser.html in Chrome or Edge without a window, and prints the results. Usage: node run-browser.js
import {spawn} from 'node:child_process';
import {existsSync, mkdtempSync, readFileSync, rmSync} from 'node:fs';
import {createServer} from 'node:http';
import {tmpdir} from 'node:os';
import {extname, join, normalize, sep} from 'node:path';
import {fileURLToPath} from 'node:url';

const root = fileURLToPath(new URL('../../', import.meta.url));
const types = {
  '.html': 'text/html',
  '.js': 'text/javascript',
  '.css': 'text/css',
  '.svg': 'image/svg+xml',
  '.csv': 'text/csv',
  '.woff2': 'font/woff2'
};
const browser = [
  process.env.BROWSER, 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  '/usr/bin/google-chrome', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
].find(path => path && existsSync(path));
if (!browser) {
  console.log('Chrome or Edge is needed for the browser tests. Set BROWSER to its path.');
  process.exit(1);
}

let report;
const reported = new Promise(done => report = done);
const server = createServer((request, response) => {
  if (request.method === 'POST') {
    let text = '';
    request.on('data', part => text += part).on('end', () => {
      response.end();
      report(text);
    });
    return;
  }
  const file = normalize(join(root, decodeURIComponent(new URL(request.url, 'http://x').pathname)));
  if (!file.startsWith(normalize(root + sep)) || !existsSync(file) || !types[extname(file)]) return response.writeHead(404).end();
  response.writeHead(200, { 'Content-Type': types[extname(file)] }).end(readFileSync(file));
});
await new Promise(done => server.listen(0, '127.0.0.1', done));

const profile = mkdtempSync(join(tmpdir(), 'p3100d-browser-test-'));
const chrome = spawn(
    browser,
    [
      '--headless=new', '--no-first-run', '--disable-gpu', '--user-data-dir=' + profile,
      'http://localhost:' + server.address().port + '/web/tests/browser.html?report'
    ],
    { stdio: 'ignore' });
const late = setTimeout(() => report('FAIL the browser did not answer in 60 seconds'), 60000);
const text = await reported;
clearTimeout(late);
console.log(text.trim());
if (process.env.GITHUB_ACTIONS)
  for (const line of text.split('\n').filter(l => l.startsWith('FAIL'))) console.log('::error::' + line);
const closed = new Promise(done => chrome.on('exit', done));
chrome.kill();
await closed;
server.close();
server.closeAllConnections();
// Chrome can hold on to its temporary folder for a moment. A folder that stays says nothing about the page.
for (let i = 0; i < 20 && existsSync(profile); i++) {
  await new Promise(done => setTimeout(done, 250));
  try {
    rmSync(profile, { recursive: true, force: true });
  } catch (e) {
    if (i === 19) console.log('Could not remove ' + profile);
  }
}
process.exitCode = /All browser tests passed/.test(text) ? 0 : 1;
