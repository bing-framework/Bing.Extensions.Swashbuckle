const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const { readFileSync } = require('node:fs');
const path = require('node:path');

const routes = {
  Api: { 'v1.0': '/api/demo/upload', 'v4.0': '/api/demo/testPostEnum' },
  ApiGroup: { Demo: '/api/demo', Test: '/api/test', NoGroup: '/api/values' },
  MultipleVersion: { 'v0.9': '/api/v0.9/people/{id}', 'v3.0': '/api/order' },
  MultipleVersionWithGroup: { 'Orderv2.0': '/api/order', 'Personv3.0': '/api/v3/people', 'NoGroupv2.0': '/api/v2/people' },
  NoApiGroup: { v1: '/api/values/getBySource' }
};

routes.ApiGroup_v5 = routes.ApiGroup;
routes.Api_v6 = routes.Api;

for (const [name, expected] of Object.entries(routes)) {
  const legacy = name === 'ApiGroup_v5';
  const framework = legacy ? 'net5.0' : name === 'Api_v6' ? 'net6.0' : 'net10.0';
  test(name + ' serves its MVC documents on ' + framework, async t => {
    const project = 'Bing.Samples.' + name;
    const cwd = path.resolve(__dirname, '../../samples', project);
    assert.ok(readFileSync(path.join(cwd, project + '.csproj'), 'utf8').includes('<TargetFramework>' + framework + '</TargetFramework>'));
    const assembly = name === 'Api_v6' ? 'Bing.Samples.Api' : project;
    const host = legacy && process.env.DOTNET5_HOST ? process.env.DOTNET5_HOST : 'dotnet';
    const child = spawn(host, [`output/release/${framework}/${assembly}.dll`, '--urls', 'http://127.0.0.1:0'],
      { cwd, windowsHide: true, env: { ...process.env, 'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information' } });
    t.after(() => child.kill());
    const address = await new Promise((resolve, reject) => {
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
    const ui = await fetch(address + '/swagger/index.html');
    assert.equal(ui.status, 200);
    const urls = [...new Set((await ui.text()).match(/[^"'\s,]+\/swagger\.json/g))];
    const documents = new Map();
    for (const url of urls) {
      const response = await fetch(new URL(url, ui.url));
      assert.equal(response.status, 200, url);
      const doc = await response.json();
      if (name === 'Api' || name === 'Api_v6') assert.equal(doc.swagger, '2.0', url);
      else assert.match(doc.openapi, /^3\./, url);
      assert.ok(doc.paths, url);
      if ((name === 'Api' || name === 'Api_v6') && url.endsWith('/v1.0/swagger.json')) {
        assert.equal(doc.paths['/api/values'].get.summary, '获取示例值列表');
      }
      documents.set(url.split('/').at(-2), doc.paths);
    }
    if (name.startsWith('MultipleVersion')) {
      const order = address + '/api/order/42';
      const customers = [];
      for (const suffix of ['', '?api-version=1.0', '?api-version=2.0']) {
        const response = await fetch(order + suffix);
        assert.equal(response.status, 200, name + suffix);
        const body = await response.json();
        customers.push(body.Customer ?? body.customer);
      }
      assert.ok(customers.every(Boolean));
      assert.equal(customers[0], customers[1]);
      assert.notEqual(customers[1], customers[2]);
      assert.equal((await fetch(order + '?api-version=99.0')).status, 400);
    }
    if (name === 'Api_v6') {
      const query = await fetch(address + '/api/demo/query');
      assert.equal(query.status, 200, await query.text());
    }
    for (const [group, route] of Object.entries(expected)) {
      assert.ok(documents.get(group)?.[route], group + ' missing ' + route);
      if (name === 'ApiGroup' || legacy) {
        const result = await fetch(address + route, { headers: { Origin: 'https://example.org' } });
        assert.equal(result.status, 200);
        assert.equal(result.headers.get('access-control-allow-origin'), '*');
        assert.equal(result.headers.get('access-control-allow-credentials'), null);
        assert.deepEqual(await result.json(), ['value1', 'value2']);
      }
    }
  });
}
