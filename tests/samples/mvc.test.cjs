const { test } = require('node:test');
const assert = require('node:assert/strict');
const startHost = require('./start-host.cjs');
const { readFileSync, mkdirSync, writeFileSync } = require('node:fs');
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

const versions = ['v0.9', 'v1.0', 'v2.0', 'v3.0'];
const groups = ['Demo', 'NoGroup', 'Order', 'Person', 'Test'];
const inventory = {
  Api: [...versions, 'v4.0'],
  ApiGroup: groups,
  MultipleVersion: versions,
  MultipleVersionWithGroup: groups.flatMap(group => versions.map(version => group + version)),
  NoApiGroup: ['v1']
};
const populated = {
  ApiGroup: ['Demo', 'NoGroup', 'Test'],
  MultipleVersionWithGroup: ['NoGroupv0.9', 'NoGroupv1.0', 'NoGroupv2.0', 'Orderv2.0', 'Orderv3.0', 'Personv3.0']
};

for (const [name, expected] of Object.entries(routes)) {
  const legacy = name === 'ApiGroup_v5';
  const framework = legacy ? 'net5.0' : name === 'Api_v6' ? 'net6.0' : 'net10.0';
  test(name + ' serves its MVC documents on ' + framework, async t => {
    const project = 'Bing.Samples.' + name;
    const cwd = path.resolve(__dirname, '../../samples', project);
    assert.ok(readFileSync(path.join(cwd, project + '.csproj'), 'utf8').includes('<TargetFramework>' + framework + '</TargetFramework>'));
    const assembly = name === 'Api_v6' ? 'Bing.Samples.Api' : project;
    const host = legacy && process.env.DOTNET5_HOST ? process.env.DOTNET5_HOST : 'dotnet';
    const address = await startHost(t, host, [`output/release/${framework}/${assembly}.dll`], cwd);
    const ui = await fetch(address + '/swagger/index.html');
    assert.equal(ui.status, 200);
    const urls = [...new Set((await ui.text()).match(/[^"'\s,]+\/swagger\.json/g))];
    const documents = new Map();
    for (const url of urls) {
      const response = await fetch(new URL(url, ui.url));
      assert.equal(response.status, 200, url);
      const raw = await response.text();
      const doc = JSON.parse(raw);
      if (name === 'Api' || name === 'Api_v6') assert.equal(doc.swagger, '2.0', url);
      else assert.match(doc.openapi, /^3\./, url);
      assert.ok(doc.paths, url);
      if (process.env.MVC_CONTRACT_OUTPUT) {
        const directory = process.env.MVC_CONTRACT_OUTPUT;
        mkdirSync(directory, { recursive: true });
        const group = url.split('/').at(-2);
        writeFileSync(path.join(directory, name + '-' + encodeURIComponent(group) + '.json'), raw);
      }
      if (name === 'ApiGroup' || legacy) {
        const ids = new Set();
        for (const [route, operations] of Object.entries(doc.paths)) {
          for (const [verb, operation] of Object.entries(operations)) {
            if (!['get', 'post', 'put', 'delete', 'patch'].includes(verb)) continue;
            assert.ok(operation.operationId, url + ' missing operationId for ' + verb + ' ' + route);
            assert.ok(!ids.has(operation.operationId), url + ' duplicate ' + operation.operationId);
            ids.add(operation.operationId);
          }
        }
      }
      if (name === 'ApiGroup' && url.endsWith('/Demo/swagger.json')) {
        const route = '/api/notices/{kind}';
        assert.ok(doc.paths[route]?.get, 'Demo missing GET ' + route);
        const operation = doc.paths[route].get;
        assert.equal(operation.operationId, 'GetNotice');
        assert.equal(operation.responses['404'].description, '未知渠道');
        assert.equal((await fetch(address + '/api/notices/unknown')).status, 404);
        assert.equal(operation.summary, '按类型读取通知');
        assert.equal(operation.description, '返回指定渠道的通知。');
        const response = operation.responses['200'];
        assert.equal(response.description, '通知详情');
        const schemas = doc.components.schemas;
        const ref = type => '#/components/schemas/' + type;
        const mapping = { email: ref('EmailNotice'), sms: ref('SmsNotice') };
        assert.deepEqual(response.content['application/json'].schema.oneOf.map(s => s.$ref).sort(), Object.values(mapping));
        assert.deepEqual(schemas.Notice.discriminator, { propertyName: 'Kind', mapping });
        assert.ok(schemas.Notice.required.includes('Kind'));
        // allOf 的每个子模式都单独验证完整对象，必须允许对方声明的字段。
        assert.notEqual(schemas.Notice.additionalProperties, false);
        assert.notEqual(schemas.Notice.properties.Kind.nullable, true);
        assert.equal(schemas.Notice.properties.Id.description, '通知编号');
        for (const [kind, target] of Object.entries(mapping)) {
          const type = target.split('/').at(-1);
          assert.ok(schemas[type].allOf.some(s => s.$ref === ref('Notice')));
          assert.notEqual(schemas[type].additionalProperties, false);
          assert.deepEqual(schemas[type].properties.Kind.enum, [kind]);
          const value = await (await fetch(address + '/api/notices/' + kind)).json();
          assert.equal(value.Kind, kind);
          assert.equal(value.Id, 1);
          assert.ok(value[kind === 'email' ? 'Subject' : 'Number']);
        }
        const cached = await (await fetch(new URL(url, ui.url))).json();
        assert.deepEqual(cached.paths[route], doc.paths[route]);
        assert.deepEqual(cached.components.schemas, schemas);
      }
      if ((name === 'Api' || name === 'Api_v6') && url.endsWith('/v1.0/swagger.json')) {
        assert.equal(doc.paths['/api/values'].get.summary, '获取示例值列表');
      }
      documents.set(url.split('/').at(-2), doc.paths);
    }
    const family = name.replace(/_v[56]$/, '');
    assert.deepEqual(new Set(documents.keys()), new Set(inventory[family]), name + ' document inventory');
    for (const [group, paths] of documents) {
      const expectedContent = (populated[family] ?? inventory[family]).includes(group);
      assert.equal(Object.keys(paths).length > 0, expectedContent, name + ' ' + group + ' content');
    }
    if (name.startsWith('MultipleVersion') || name === 'Api' || name === 'Api_v6') {
      const orderVersions = [...documents].filter(([, paths]) => paths['/api/order/{id}']?.get);
      for (const version of ['v0.9', 'v1.0']) {
        const group = orderVersions.find(([group]) => group.endsWith(version));
        assert.ok(group, name + ' missing order ' + version);
        assert.equal(group[1]['/api/order/{id}'].get.deprecated ?? false, version === 'v0.9', group[0]);
      }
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
