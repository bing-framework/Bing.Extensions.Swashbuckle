'use strict';

// Only the Python reading model reaches this process. Never navigate to input HTML.
const fs = require('node:fs');
const path = require('node:path');
const readline = require('node:readline');

const lines = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
let browser;
let cancelled = false;
let started = false;
async function cancel() {
  cancelled = true;
  if (browser) await browser.close().catch(() => {});
}
process.on('SIGINT', cancel);
process.on('SIGTERM', cancel);
lines.on('line', line => {
  if (started) {
    if (line === 'cancel') void cancel();
    return;
  }
  started = true;
  void print(JSON.parse(line));
});

async function print(config) {
  let failed;
  try {
    const moduleDirectory = path.resolve(config.playwrightModule);
    const version = require(path.join(moduleDirectory, 'package.json')).version;
    if (version !== '1.62.1') throw new Error(`Playwright 1.62.1 is required; found ${version}`);
    const { chromium } = require(moduleDirectory);
    if (!fs.existsSync(chromium.executablePath())) {
      throw new Error('The pinned Playwright Chromium binary is missing. Provision it explicitly before exporting.');
    }
    if (cancelled) throw new Error('PDF export cancelled');
    browser = await chromium.launch({ headless: true, args: [
      '--disable-background-networking', '--disable-component-update', '--disable-domain-reliability',
      '--disable-sync', '--no-first-run', '--metrics-recording-only',
    ] });
    if (cancelled) throw new Error('PDF export cancelled');
    const context = await browser.newContext({ javaScriptEnabled: false, serviceWorkers: 'block',
      offline: true, acceptDownloads: false });
    let blockedRequests = 0;
    await context.route('**/*', route => {
      blockedRequests++;
      return route.abort('blockedbyclient');
    });
    const page = await context.newPage();
    page.setDefaultTimeout(config.timeoutMs);
    await page.emulateMedia({ media: 'print' });
    await page.setContent(config.html, { waitUntil: 'load', timeout: config.timeoutMs });
    if (cancelled) throw new Error('PDF export cancelled');
    await page.pdf({ path: config.output, format: config.paper, landscape: config.landscape,
      printBackground: true, tagged: true, outline: true, displayHeaderFooter: true,
      headerTemplate: '<span></span>',
      footerTemplate: '<div style="font-family:Arial,sans-serif;font-size:8px;color:#555;width:100%;text-align:center">Page <span class="pageNumber"></span> / <span class="totalPages"></span></div>',
      margin: { top: '20mm', right: '25.4mm', bottom: '20mm', left: '25.4mm' } });
    if (cancelled) throw new Error('PDF export cancelled');
    process.stdout.write(JSON.stringify({ engine: `playwright/${version}`, blockedRequests,
      bytes: fs.statSync(config.output).size }) + '\n');
  } catch (error) {
    failed = error;
  } finally {
    if (browser) await browser.close().catch(() => {});
    lines.close();
    process.stdin.destroy();
  }
  if (failed) {
    process.stderr.write((failed && failed.message ? failed.message : String(failed)) + '\n');
    process.exitCode = cancelled ? 130 : 1;
  }
}
