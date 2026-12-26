'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { contract } = require('../../eng/contract/parity.cjs');

const sample = {
  openapi: '3.0.1', servers: [{url:'https://example.test'}],
  components: {securitySchemes:{Bearer:{type:'http',scheme:'bearer'}}},
  paths: {'/items': {post: {
    operationId:'save', security:[{Bearer:[]}],
    parameters:[{name:'q',in:'query',required:true}],
    requestBody:{content:{'multipart/form-data':{schema:{required:['file','note'],properties:{file:{type:'string',format:'binary'}}}}}},
    responses:{200:{description:'ok'}}
  }}}
};
test('only deployment addresses, prose and set order vary in the sample', () => {
  const other = structuredClone(sample);
  delete other.servers;
  other.paths['/items'].post.responses[200].description = 'success';
  other.paths['/items'].post.requestBody.content['multipart/form-data'].schema.required.reverse();
  assert.deepEqual(contract(other), contract(sample));
});
test('inline response required fields are sets, while example arrays and missing fields still differ', () => {
  const schema = { type: 'array', items: { type: 'object', required: ['id', 'name'] } };
  for (const response of [
    { schema },
    { content: { 'application/json': { schema, example: { required: ['id', 'name'] } } } }
  ]) {
    const original = structuredClone(sample);
    original.paths['/items'].post.responses[200] = response;
    const other = structuredClone(original);
    const body = other.paths['/items'].post.responses[200];
    const media = body.content?.['application/json'] ?? body;
    media.schema.items.required.reverse();
    assert.deepEqual(contract(other), contract(original));
    assert.deepEqual(media.schema.items.required, ['name', 'id']);
    if (media.example) {
      media.example.required.reverse();
      assert.notDeepEqual(contract(other), contract(original));
      media.example.required.reverse();
    }
    media.schema.items.required.pop();
    assert.notDeepEqual(contract(other), contract(original));
  }
});
for (const [name, mutate] of Object.entries({
  path: (_,d) => delete d.paths['/items'],
  method: (_,d) => d.paths['/items'].put = {},
  operationId: o => o.operationId = 'changed',
  deprecated: o => o.deprecated = true,
  parameter: o => o.parameters[0].required = false,
  upload: o => delete o.requestBody.content['multipart/form-data'].schema.properties.file.format,
  response: o => delete o.responses[200],
  security: o => o.security = [],
  scheme: (_,d) => d.components.securitySchemes.Bearer.scheme = 'basic',
  field: o => o.requestBody.content['multipart/form-data'].schema.properties.description = {type:'string'}
})) test('detects drift in ' + name, () => {
  const other = structuredClone(sample);
  mutate(other.paths['/items'].post, other);
  assert.notDeepEqual(contract(other), contract(sample));
});
