const { spawn } = require('node:child_process');
const { once } = require('node:events');
const net = require('node:net');
const path = require('node:path');
const fs = require('node:fs');

const root = path.resolve(__dirname, '../..');
const dll = path.join(root, 'samples/Bing.Samples.Api_v10/bin/Release/net10.0/Bing.Samples.Api_v10.dll');
const out = path.join(root, 'artifacts/browser');
fs.mkdirSync(out, { recursive: true });

async function freePort() {
  const server = net.createServer();
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  const port = server.address().port;
  await new Promise((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
  return port;
}

async function waitForServer(base, child) {
  const deadline = Date.now() + 30_000;
  while (Date.now() < deadline) {
    if (child.exitCode !== null) throw new Error(`Sample exited with ${child.exitCode}`);
    try {
      const response = await fetch(base + '/docs/login.html', { signal: AbortSignal.timeout(1000) });
      if (response.ok) return;
    } catch { /* Kestrel may still be starting. */ }
    await new Promise(resolve => setTimeout(resolve, 150));
  }
  throw new Error('Sample did not become ready within 30 seconds');
}

async function runMode(mode) {
  const base = `http://127.0.0.1:${await freePort()}`;
  const log = fs.openSync(path.join(out, `server-${mode}.log`), 'w');
  const server = spawn('dotnet', [dll, '--urls', base, '--Swagger:TokenStorage', mode], {
    cwd: root, windowsHide: true, stdio: ['ignore', log, log]
  });
  fs.closeSync(log);
  // Observe startup errors immediately and retain the exit promise for cleanup.
  const stopped = once(server, 'exit');
  stopped.catch(() => {});
  try {
    await waitForServer(base, server);
    const flow = spawn(process.execPath, [path.join(__dirname, 'flow.cjs'), base, mode], {
      cwd: root, windowsHide: true, stdio: 'inherit'
    });
    const [code] = await once(flow, 'exit');
    if (code !== 0) throw new Error(`Browser flow failed for ${mode}: ${code}`);
  } finally {
    if (server.exitCode === null) server.kill();
    await stopped;
  }
}

(async () => {
  if (!fs.existsSync(dll)) throw new Error('Build samples/Bing.Samples.Api_v10 in Release before running browser tests.');
  for (const mode of ['Session', 'Local']) await runMode(mode);
})().catch(error => { console.error(error); process.exitCode = 1; });
