const { spawn } = require('node:child_process');
const { once } = require('node:events');
const net = require('node:net');
const path = require('node:path');
const fs = require('node:fs');

const root = path.resolve(__dirname, '../..');
const out = path.join(root, 'artifacts/fluentvalidation/sdk-http');
const sample = path.join(root, 'samples/Bing.Samples.FluentValidation/bin/Release/net10.0/Bing.Samples.FluentValidation.dll');
fs.mkdirSync(out, { recursive: true });

async function freePort() {
  const socket = net.createServer().listen(0, '127.0.0.1');
  await once(socket, 'listening');
  const port = socket.address().port;
  await new Promise((resolve, reject) => socket.close(error => error ? reject(error) : resolve()));
  return port;
}

async function ready(base, server) {
  const deadline = Date.now() + 30_000;
  while (Date.now() < deadline) {
    if (server.exitCode !== null || server.signalCode !== null) throw new Error('Sample exited before startup');
    try {
      if ((await fetch(base + '/docs/login.html', { signal: AbortSignal.timeout(1000) })).ok) return;
    } catch { /* Wait for Kestrel startup. */ }
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  throw new Error('SDK sample startup exceeded 30 seconds');
}

async function run(name, executable, args) {
  const log = fs.openSync(path.join(out, name + '.log'), 'w');
  const child = spawn(executable, args, { cwd: root, windowsHide: true, stdio: ['ignore', log, log] });
  fs.closeSync(log);
  const timer = setTimeout(() => child.kill(), 60_000);
  try {
    const [code, signal] = await once(child, 'exit');
    if (code !== 0) throw new Error(`${name} failed (${code ?? signal}). See ${path.join(out, name + '.log')}`);
    console.log(`${name}: PASS`);
  } finally { clearTimeout(timer); }
}

(async () => {
  const base = `http://127.0.0.1:${await freePort()}`;
  const log = fs.openSync(path.join(out, 'server.log'), 'w');
  const server = spawn('dotnet', [sample, '--urls', base], { cwd: root, windowsHide: true, stdio: ['ignore', log, log] });
  fs.closeSync(log);
  const stopped = once(server, 'exit');
  stopped.catch(() => {});
  const results = [];
  try {
    await ready(base, server);
    for (const tfm of ['net6.0', 'net10.0']) {
      await run('csharp-' + tfm, 'dotnet', [path.join(root, `tests/FluentValidation.SdkConsumer/bin/Release/${tfm}/FluentValidation.SdkConsumer.dll`), base, path.join(out, `csharp-${tfm}.json`)]);
      results.push({ consumer: 'csharp-' + tfm, status: 'PASS' });
    }
    await run('typescript', process.execPath, [path.join(root, 'artifacts/fluentvalidation/typescript-consumer/tests/SdkConsumer.TypeScript/FluentValidation.js'), base, path.join(out, 'typescript.json')]);
    results.push({ consumer: 'typescript', status: 'PASS' });
    fs.writeFileSync(path.join(out, 'summary.json'), JSON.stringify({ status: 'PASS', results }, null, 2));
    console.log('FV_SDK_HTTP_PASS');
  } catch (error) {
    fs.writeFileSync(path.join(out, 'summary.json'), JSON.stringify({ status: 'FAIL', results, error: error.message }, null, 2));
    throw error;
  } finally {
    if (server.exitCode === null && server.signalCode === null) server.kill();
    await stopped;
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
