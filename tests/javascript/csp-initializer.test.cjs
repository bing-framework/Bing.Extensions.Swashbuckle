const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const resources = path.resolve(__dirname, '../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources');

function harness(config = {}, interceptors = {}) {
    const sandbox = vm.createContext({ URL }, { codeGeneration: { strings: false, wasm: false } });
    vm.runInContext(`
        var initialized = false, oauth, received;
        var window = { location: { href: 'https://docs.test/tenant/docs/index.html' },
            addEventListener: function(event, callback) { this.load = callback; },
            BingSwaggerCallbackRegistry: { ready: function() { window.ready = true; }, request: async function(r) { return r; } } };
        var document = { cookie: '', getElementById: function() { return { textContent: payload, remove: function() {} }; } };
        var SwaggerUIStandalonePreset = {};
        var SwaggerUIBundle = function(config) { initialized = true; received = config; config.onComplete?.(); return { initOAuth: function(value) { oauth = value; } }; };
        SwaggerUIBundle.presets = { apis: {} };
        SwaggerUIBundle.plugins = { DownloadUrl: function() {} };
        var BingSwaggerAuthorization = function() {};
    `, sandbox);
    sandbox.payload = JSON.stringify({ config, oauth: { clientId: '</script>' }, interceptors });
    // 浏览器分支把注册器挂到 window。
    vm.runInContext(fs.readFileSync(path.join(resources, 'registered-callbacks.js'), 'utf8'), sandbox);
    sandbox.BingSwaggerCallbacks = sandbox.window.BingSwaggerCallbacks;
    vm.runInContext(fs.readFileSync(path.join(resources, 'csp-initializer.js'), 'utf8'), sandbox);
    return sandbox;
}

test('strict initializer runs without eval and preserves registered callbacks and OAuth data', () => {
    const sandbox = harness({ bing_registered_callbacks: { onComplete: 'ready', requestInterceptor: 'request' }, urls: [{ url: '../swagger/v1.json' }] });
    vm.runInContext('window.load()', sandbox);
    assert.equal(sandbox.initialized, true);
    assert.equal(sandbox.window.ready, true);
    assert.equal(sandbox.received.urls[0].url, 'https://docs.test/tenant/swagger/v1.json');
    assert.equal(sandbox.oauth.clientId, '</script>');
    assert.equal(sandbox.received.requestInterceptor, sandbox.window.BingSwaggerCallbackRegistry.request);
});

test('strict initializer rejects unregistered code before Swagger UI is initialized', () => {
    for (const [config, interceptors] of [
        [{ onComplete: 'window.pwned = true' }, {}],
        [{ plugins: ['window.pwned = true'] }, {}],
        [{}, { RequestInterceptorFunction: 'window.pwned = true' }],
        [{}, { ResponseInterceptorFunction: 'window.pwned = true' }],
        [{ bing_registered_callbacks: { onComplete: '__proto__' } }, {}]
    ]) {
        const sandbox = harness(config, interceptors);
        assert.throws(() => vm.runInContext('window.load()', sandbox), /disabled|not registered/);
        assert.equal(sandbox.initialized, false);
        assert.equal(sandbox.window.pwned, undefined);
    }
});
