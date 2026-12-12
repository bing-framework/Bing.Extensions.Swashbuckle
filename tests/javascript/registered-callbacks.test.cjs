const test = require('node:test');
const assert = require('node:assert/strict');
const configure = require('../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/registered-callbacks.js');
const vm = require('node:vm');
const fs = require('node:fs');

test('registration executes with VM string code generation forbidden', () => {
    const context = vm.createContext({}, { codeGeneration: { strings: false, wasm: false } });
    vm.runInContext(fs.readFileSync(require.resolve('../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/registered-callbacks.js'), 'utf8'), context);
    assert.equal(vm.runInContext(`
        var config = { bing_registered_callbacks: { onComplete: 'done' } };
        BingSwaggerCallbacks(config, {}, { BingSwaggerCallbackRegistry: { done: () => 42 } });
        config.onComplete();
    `, context), 42);
});

test('registered functions retain async identity without dynamic evaluation', async () => {
    const request = async value => ({ ...value, handled: true });
    const plugin = () => ({});
    const config = { bing_registered_callbacks: JSON.stringify({ requestInterceptor: 'request', plugins: ['plugin'] }) };
    configure(config, {}, { BingSwaggerCallbackRegistry: { request, plugin } });
    assert.equal(config.requestInterceptor, request);
    assert.equal((await config.requestInterceptor({})).handled, true);
    assert.deepEqual(config.plugins, [plugin]);
});
test('missing and inherited registrations fail before any callback executes', () => {
    for (const name of ['missing', 'constructor', '__proto__'])
        assert.throws(() => configure({ bing_registered_callbacks: { onComplete: name } }, {}, {}), /not registered/);
});
test('strict callbacks reject legacy code strings', () => {
    assert.throws(() => configure({ bing_registered_callbacks: {}, onComplete: 'function(){}' }, {}, {}), /disabled/);
    assert.throws(() => configure({ bing_registered_callbacks: {} }, { RequestInterceptorFunction: '() => {}' }, {}), /disabled/);
    assert.throws(() => configure({ bing_registered_callbacks: {}, plugins: ['() => {}'] }, {}, {}), /disabled/);
});
