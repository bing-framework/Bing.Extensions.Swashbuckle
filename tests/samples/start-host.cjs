const { spawn } = require('node:child_process');

module.exports = function startHost(t, host, args, cwd, env = {}) {
  const child = spawn(host, [...args, '--urls', 'http://127.0.0.1:0'],
    { cwd, windowsHide: true, env: { ...process.env, ...env, 'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information' } });
  t.after(() => child.kill());
  return new Promise((resolve, reject) => {
    let log = '';
    const timer = setTimeout(() => reject(new Error(log)), 15000);
    child.once('exit', () => { clearTimeout(timer); reject(new Error(log)); });
    child.stderr.on('data', data => { log += data; });
    child.stdout.on('data', data => {
      log += data;
      const match = log.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
      if (match) { clearTimeout(timer); resolve(match[1]); }
    });
  });
}
