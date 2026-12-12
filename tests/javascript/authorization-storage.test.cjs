const test = require("node:test");
const assert = require("node:assert/strict");
const configure = require("../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/authorization-storage.js");
function memoryStorage() {
    const items = new Map();
    return { items, get length() { return items.size; }, key: index => [...items.keys()][index] ?? null,
        getItem: key => items.get(key) ?? null, setItem: (key, value) => items.set(key, value), removeItem: key => items.delete(key) };
}
function harness(mode = "Session", extra = {}) {
    const browser = { sessionStorage: memoryStorage(), localStorage: memoryStorage(),
        location: { pathname: "/tenant/docs/index.html", href: "https://example.test/tenant/docs/index.html" } };
    const requestInterceptor = async request => ({ ...request, custom: true });
    const config = { token_storage_cache_type: mode, token_storage_security_definitions: ["Bearer", "QueryKey"],
        url: "/openapi/v1.json", persistAuthorization: true, requestInterceptor, ...extra };
    let state = {}, url = config.url;
    let schemas = { Bearer: { type: "http", scheme: "bearer" }, QueryKey: { type: "apiKey", name: "api_key", in: "query" } };
    const system = {
        authSelectors: { authorized: () => ({ toJS: () => state }) },
        specSelectors: { securityDefinitions: () => ({ toJS: () => schemas }), url: () => url },
        authActions: {
            authorize: value => {
                // Swagger UI 的普通 AUTHORIZE 不处理 OAuth2，不能用无条件合并掩盖恢复缺陷。
                for (const [name, auth] of Object.entries(value)) if (auth.schema?.type !== "oauth2") state[name] = auth;
                return value;
            },
            authorizeOauth2: ({ auth, token }) => { state[auth.name] = { ...auth, token }; return token; },
            authorizeRequest: value => value,
            authPopup: (url, value) => value,
            logout: names => { names.forEach(name => delete state[name]); return "logged-out"; }
        },
        specActions: {
            updateUrl: value => { url = value; return value; },
            updateJsonSpec: value => { if (value) schemas = value; return value; }
        }
    };
    configure(config, browser);
    const plugin = config.plugins.at(-1)(system), wrap = plugin.statePlugins.auth.wrapActions;
    for (const name of Object.keys(system.authActions))
        if (wrap[name]) system.authActions[name] = wrap[name](system.authActions[name], system);
    for (const name of ["updateUrl", "updateJsonSpec"]) system.specActions[name] = plugin.statePlugins.spec.wrapActions[name](system.specActions[name], system);
    system.specActions.updateJsonSpec();
    const key = (name, doc = url) => "bing.swagger.authorization.v3:" + JSON.stringify(["/tenant/docs/",
        config.token_storage_share_documents ? "shared" : new URL(doc, browser.location.href).href.replace(/#.*$/, ""), name]);
    const authorize = (name, value) => system.authActions.authorize({ [name]: { value, schema: schemas[name] } });
    const chosen = () => mode === "Session" ? browser.sessionStorage : browser.localStorage;
    return { config, system, wrap, browser, key, authorize, chosen, requestInterceptor,
        rawAuthorize: value => { state = { ...state, ...value }; } };
}

const oauthSchema = { type: "oauth2", flows: { clientCredentials: { tokenUrl: "/token", scopes: { read: "Read" } } } };
function oauthHarness(mode = "Session") {
    const h = harness(mode, { token_storage_security_definitions: ["OAuth", "Bearer"] });
    h.system.specActions.updateJsonSpec({ OAuth: oauthSchema, Bearer: { type: "http", scheme: "bearer" } });
    return h;
}
function oauthAuth() {
    // Swagger UI 将 OpenAPI 3 flows 展平为选中的 OAuth flow，恢复时必须保留这些信息。
    return { name: "OAuth", schema: { type: "oauth2", flow: "clientCredentials", tokenUrl: "/token", scopes: { read: "Read" } }, scopes: ["read"], clientId: "demo" };
}
for (const mode of ["Session", "Local"]) {
    test(`${mode} persists only OAuth restoration fields without changing live credentials`, () => {
        const h = oauthHarness(mode);
        const auth = { ...oauthAuth(), clientSecret: "secret", username: "user", password: "password", codeVerifier: "pkce" };
        const token = { access_token: "access", token_type: "bearer", expires_in: 3600, scope: "read", refresh_token: "refresh", id_token: "identity" };
        h.system.authActions.authorizeOauth2({ auth, token: { ...token, clientSecret: "echoed-secret" } });
        const saved = JSON.parse(h.chosen().getItem(h.key("OAuth"))).auth;
        assert.deepEqual(Object.keys(saved).sort(), ["clientId", "name", "schema", "scopes", "token"]);
        assert.deepEqual(saved.token, token);
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth.clientSecret, "secret");
        h.config.onComplete();
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth.clientSecret, undefined);
        assert.deepEqual(h.system.authSelectors.authorized().toJS().OAuth.token, token);
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth.schema.flow, "clientCredentials");
    });
    test(`${mode} scrubs existing OAuth records in inactive documents while preserving unrelated records`, () => {
        const h = oauthHarness(mode);
        h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token: { access_token: "saved" } });
        const legacy = JSON.parse(h.chosen().getItem(h.key("OAuth")));
        Object.assign(legacy.auth, { clientSecret: "old-secret", password: "old-password", codeVerifier: "old-pkce" });
        const raw = JSON.stringify(legacy), otherUi = 'bing.swagger.authorization.v3:["/other/","shared","OAuth"]';
        const current = h.key("OAuth"), inactive = h.key("OAuth", "/openapi/v2.json");
        for (const key of [current, inactive, otherUi, h.key("Unmanaged")]) h.chosen().setItem(key, raw);
        h.chosen().setItem(h.key("Bearer"), "broken json");
        if (mode === "Session") Object.defineProperty(h.browser, "localStorage", { get() { throw new Error("must not access localStorage"); } });
        else Object.defineProperty(h.browser, "sessionStorage", { get() { throw new Error("must not access sessionStorage"); } });
        h.config.onComplete();
        for (const key of [current, inactive]) {
            const saved = JSON.parse(h.chosen().getItem(key)).auth;
            assert.equal(saved.clientSecret, undefined);
            assert.equal(saved.password, undefined);
            assert.equal(saved.codeVerifier, undefined);
            assert.equal(saved.token.access_token, "saved");
        }
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth.token.access_token, "saved");
        assert.equal(h.chosen().getItem(otherUi), raw);
        assert.equal(h.chosen().getItem(h.key("Unmanaged")), raw);
    });
    test(`${mode} logout rejects pending OAuth requests and popup callbacks but allows new authorization`, () => {
        const h = oauthHarness(mode), request = oauthAuth(), popup = oauthAuth();
        h.authorize("Bearer", "unaffected");
        h.system.authActions.authorizeRequest({ auth: request });
        h.system.authActions.authPopup("/authorize", { auth: popup });
        h.system.authActions.logout(["OAuth"]);
        h.system.authActions.authorizeOauth2({ auth: request, token: { access_token: "late-request" } });
        h.system.authActions.authorizeRequest({ auth: popup });
        h.system.authActions.authorizeOauth2({ auth: popup, token: { access_token: "late-popup" } });
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
        assert.equal(h.chosen().getItem(h.key("OAuth")), null);
        assert.equal(h.system.authSelectors.authorized().toJS().Bearer.value, "unaffected");
        const next = oauthAuth();
        h.system.authActions.authorizeRequest({ auth: next });
        h.system.authActions.authorizeOauth2({ auth: next, token: { access_token: "new" } });
        h.system.authActions.authorizeOauth2({ auth: request, token: { access_token: "old-again" } });
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth.token.access_token, "new");
        assert.equal(JSON.parse(h.chosen().getItem(h.key("OAuth"))).auth.token.access_token, "new");
    });
}
test("logging out one OAuth scheme does not invalidate another scheme's pending request", () => {
    const h = harness("Local", { token_storage_security_definitions: ["OAuth", "Other"] });
    h.system.specActions.updateJsonSpec({ OAuth: oauthSchema, Other: oauthSchema });
    const first = oauthAuth(), second = { ...oauthAuth(), name: "Other" };
    h.system.authActions.authorizeRequest({ auth: first });
    h.system.authActions.authorizeRequest({ auth: second });
    h.system.authActions.logout(["OAuth"]);
    h.system.authActions.authorizeOauth2({ auth: second, token: { access_token: "other" } });
    h.system.authActions.authorizeOauth2({ auth: first, token: { access_token: "old" } });
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.system.authSelectors.authorized().toJS().Other.token.access_token, "other");
    assert.equal(h.chosen().items.size, 1);
});
for (const reauthorize of [false, true]) {
    test(`async OAuth completion after logout is discarded (new authorization: ${reauthorize})`, async () => {
        const h = oauthHarness();
        h.authorize("Bearer", "unaffected");
        let release;
        const action = h.wrap.authorizeOauth2(payload => new Promise(resolve => { release = () => {
            h.rawAuthorize({ OAuth: { ...payload.auth, token: payload.token } });
            resolve("async-result");
        }; }));
        const pending = action({ auth: oauthAuth(), token: { access_token: "old" } });
        h.system.authActions.logout(["OAuth"]);
        if (reauthorize) h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token: { access_token: "new" } });
        release();
        assert.equal(await pending, "async-result");
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth?.token.access_token, reauthorize ? "new" : undefined);
        assert.equal(h.system.authSelectors.authorized().toJS().Bearer.value, "unaffected");
        assert.equal(h.chosen().getItem(h.key("OAuth")) !== null, reauthorize);
    });
}
test("logout also invalidates an asynchronous OAuth restoration from storage", async () => {
    const h = oauthHarness();
    h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token: { access_token: "stored" } });
    let release, restoring;
    const action = h.wrap.authorizeOauth2(payload => new Promise(resolve => { release = () => {
        h.rawAuthorize({ OAuth: { ...payload.auth, token: payload.token } });
        resolve("restored");
    }; }));
    h.system.authActions.authorizeOauth2 = payload => restoring = action(payload);
    h.config.onComplete();
    h.system.authActions.logout(["OAuth"]);
    release();
    assert.equal(await restoring, "restored");
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.chosen().getItem(h.key("OAuth")), null);
});
for (const mode of ["Session", "Local"]) {
    test(`${mode} saves OAuth2, restores its token and selected flow, and isolates documents`, () => {
        const h = oauthHarness(mode);
        const token = { access_token: "v1-oauth", token_type: "bearer" };
        h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token });
        assert.deepEqual(JSON.parse(h.chosen().getItem(h.key("OAuth"))).auth.token, token);
        h.authorize("Bearer", "ordinary");
        h.config.onComplete();
        let auth = h.system.authSelectors.authorized().toJS();
        assert.deepEqual(auth.OAuth.token, token);
        assert.equal(auth.OAuth.schema.flow, "clientCredentials");
        assert.equal(auth.Bearer.value, "ordinary");
        h.system.specActions.updateUrl("/openapi/v2.json"); h.system.specActions.updateJsonSpec();
        assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
        h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token: { access_token: "v2-oauth" } });
        h.system.specActions.updateUrl("/openapi/v1.json"); h.system.specActions.updateJsonSpec();
        assert.deepEqual(h.system.authSelectors.authorized().toJS().OAuth.token, token);
        h.system.authActions.logout(["OAuth"]);
        assert.equal(h.chosen().getItem(h.key("OAuth")), null);
        assert.ok(h.chosen().getItem(h.key("Bearer")));
        assert.ok(h.chosen().getItem(h.key("OAuth", "/openapi/v2.json")));
        assert.equal((mode === "Session" ? h.browser.localStorage : h.browser.sessionStorage).items.size, 0);
    });
}
test("OAuth2 rejects changed flows and ignores responses from a previous document", () => {
    const h = oauthHarness();
    const pending = oauthAuth();
    h.system.authActions.authorizeRequest({ auth: pending });
    h.system.specActions.updateUrl("/openapi/v2.json"); h.system.specActions.updateJsonSpec();
    h.system.authActions.authorizeOauth2({ auth: pending, token: { access_token: "late" } });
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.chosen().items.size, 0);
    h.system.authActions.authorizeOauth2({ auth: oauthAuth(), token: { access_token: "current" } });
    h.system.specActions.updateJsonSpec({ OAuth: { ...oauthSchema, flows: { clientCredentials: { tokenUrl: "/changed", scopes: {} } } } });
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.chosen().items.size, 0);
});
test("OAuth2 popup callbacks stay bound to their originating document", () => {
    const h = oauthHarness();
    const pending = oauthAuth();
    h.system.authActions.authPopup("/authorize", { auth: pending });
    h.system.specActions.updateUrl("/openapi/v2.json"); h.system.specActions.updateJsonSpec();
    // 授权码流程随后发起 token 请求，不能把弹窗来源重新标成当前文档。
    h.system.authActions.authorizeRequest({ auth: pending });
    h.system.authActions.authorizeOauth2({ auth: pending, token: { access_token: "late-popup" } });
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.chosen().items.size, 0);
});
test("Swagger 2 OAuth2 records reject changed token endpoints", () => {
    const h = oauthHarness();
    const schema = { type: "oauth2", flow: "application", tokenUrl: "/first", scopes: { read: "Read" } };
    h.system.specActions.updateJsonSpec({ OAuth: schema });
    h.system.authActions.authorizeOauth2({ auth: { ...oauthAuth(), schema }, token: { access_token: "v2-spec" } });
    h.config.onComplete();
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth.token.access_token, "v2-spec");
    h.system.specActions.updateJsonSpec({ OAuth: { ...schema, tokenUrl: "/second" } });
    assert.equal(h.system.authSelectors.authorized().toJS().OAuth, undefined);
    assert.equal(h.chosen().items.size, 0);
});
test("OAuth2 wrappers preserve asynchronous plugin results, context and rejections", async () => {
    const h = oauthHarness(), context = {};
    const payload = { auth: oauthAuth(), token: { access_token: "async" } };
    const action = h.wrap.authorizeOauth2(async function (value) {
        assert.equal(this, context);
        assert.equal(value, payload);
        h.rawAuthorize({ OAuth: { ...value.auth, token: value.token } });
        return "plugin-result";
    });
    assert.equal(await action.call(context, payload), "plugin-result");
    assert.equal(JSON.parse(h.chosen().getItem(h.key("OAuth"))).auth.token.access_token, "async");
    const error = new Error("oauth-plugin-error");
    await assert.rejects(h.wrap.authorizeOauth2(() => Promise.reject(error))(payload), error);
});
for (const mode of ["Session", "Local"]) {
    test(`${mode} persists multiple schemes and clears only the selected authorization`, () => {
        const h = harness(mode);
        h.authorize("Bearer", "bearer-value"); h.authorize("QueryKey", "query-value");
        assert.equal(JSON.parse(h.chosen().getItem(h.key("Bearer"))).auth.value, "bearer-value");
        assert.equal(h.chosen().items.size, 2);
        assert.equal(h.system.authActions.logout(["QueryKey"]), "logged-out");
        assert.equal(h.chosen().getItem(h.key("QueryKey")), null);
        assert.ok(h.chosen().getItem(h.key("Bearer")));
        assert.equal((mode === "Session" ? h.browser.localStorage : h.browser.sessionStorage).items.size, 0);
        assert.equal(h.config.persistAuthorization, false);
    });
}
test("switching documents clears managed state and restores only that document", () => {
    const h = harness();
    h.authorize("Bearer", "v1-token"); h.authorize("QueryKey", "v1-key");
    h.system.authActions.authorize({ outside: { value: "host-managed" } });
    h.system.specActions.updateUrl("/openapi/v2.json");
    assert.deepEqual(h.system.authSelectors.authorized().toJS(), { outside: { value: "host-managed" } });
    h.system.specActions.updateJsonSpec();
    h.authorize("Bearer", "v2-token");
    h.system.specActions.updateUrl("/openapi/v1.json#section"); h.system.specActions.updateJsonSpec();
    assert.equal(h.system.authSelectors.authorized().toJS().Bearer.value, "v1-token");
    assert.equal(h.system.authSelectors.authorized().toJS().QueryKey.value, "v1-key");
    assert.equal(h.chosen().items.size, 3);
});
test("explicit sharing restores compatible schemes across documents", () => {
    const h = harness("Local", { token_storage_share_documents: true });
    h.authorize("Bearer", "shared");
    h.system.specActions.updateUrl("/openapi/v2.json"); h.system.specActions.updateJsonSpec();
    assert.equal(h.system.authSelectors.authorized().toJS().Bearer.value, "shared");
});
test("changed scheme type or location rejects saved credentials", () => {
    const h = harness("Session", { token_storage_share_documents: true });
    h.authorize("QueryKey", "query-key");
    h.system.specActions.updateUrl("/openapi/v2.json");
    h.system.specActions.updateJsonSpec({ QueryKey: { type: "apiKey", name: "api_key", in: "header" } });
    assert.equal(h.system.authSelectors.authorized().toJS().QueryKey, undefined);
    assert.equal(h.chosen().getItem(h.key("QueryKey")), null);
});
test("Session never accesses localStorage and neither mode restores legacy keys", () => {
    const h = harness();
    h.browser.localStorage = new Proxy({}, { get() { throw new Error("localStorage must never be accessed"); } });
    h.browser.sessionStorage.setItem("bing.swagger.authorization.v2:/tenant/docs/:Bearer", JSON.stringify({ value: "old" }));
    h.config.onComplete();
    assert.deepEqual(h.system.authSelectors.authorized().toJS(), {});
    const local = harness("Local");
    local.browser.localStorage.setItem("bing.swagger.authorization.v2:/tenant/docs/:Bearer", JSON.stringify({ value: "old" }));
    local.config.onComplete();
    assert.deepEqual(local.system.authSelectors.authorized().toJS(), {});
});
test("restores with current definitions and preserves async callback result and context", async () => {
    const context = {};
    const h = harness("Local", { onComplete: async function (value) { assert.equal(this, context); return value + 1; } });
    h.authorize("Bearer", "saved");
    assert.equal(await h.config.onComplete.call(context, 41), 42);
    assert.equal(h.system.authSelectors.authorized().toJS().Bearer.value, "saved");
});
test("request interceptor identity and asynchronous behavior are unchanged", async () => {
    const h = harness();
    assert.equal(h.config.requestInterceptor, h.requestInterceptor);
    const headers = { Authorization: "Bearer generated-by-swagger", "X-Key": "key" };
    assert.deepEqual(await h.config.requestInterceptor({ headers }), { headers, custom: true });
});
test("wrapped async actions retain results and rejections", async () => {
    const h = harness();
    let resolve;
    const action = h.wrap.authorize(() => new Promise(r => resolve = r), h.system);
    const pending = action();
    h.authorize("Bearer", "async"); resolve(123);
    assert.equal(await pending, 123);
    const error = new Error("failed");
    await assert.rejects(h.wrap.authorize(() => Promise.reject(error), h.system)(), error);
});
test("late async actions cannot persist credentials into a different document", async () => {
    const h = harness();
    let resolve;
    const action = h.wrap.authorize(() => new Promise(r => resolve = () => {
        h.rawAuthorize({ Bearer: { value: "stale-token", schema: { type: "http", scheme: "bearer" } } });
        r(5);
    }), h.system);
    const pending = action();
    h.system.specActions.updateUrl("/openapi/v2.json"); h.system.specActions.updateJsonSpec();
    resolve(5);
    assert.equal(await pending, 5);
    assert.equal(h.chosen().items.size, 0);
    assert.equal(h.system.authSelectors.authorized().toJS().Bearer, undefined);
});
test("reloading the same URL with a changed scheme clears existing authorization", () => {
    const h = harness();
    h.authorize("QueryKey", "old-query-token");
    h.system.specActions.updateJsonSpec({ QueryKey: { type: "apiKey", name: "new_key", in: "header" } });
    assert.equal(h.system.authSelectors.authorized().toJS().QueryKey, undefined);
    assert.equal(h.chosen().getItem(h.key("QueryKey")), null);
});
test("unavailable and malformed storage does not suppress host callback", () => {
    let calls = 0;
    const h = harness("Session", { onComplete: () => ++calls });
    h.chosen().setItem(h.key("Bearer"), "bad json");
    assert.equal(h.config.onComplete(), 1);
    Object.defineProperty(h.browser, "sessionStorage", { get() { throw new Error("denied"); } });
    assert.equal(h.config.onComplete(), 2);
});
test("configuration preserves existing plugins and accepts legacy single-name configuration", () => {
    const plugin = () => ({});
    const h = harness("Session", { plugins: [plugin], token_storage_security_definitions: undefined, token_storage_security_definition: "Bearer" });
    assert.equal(h.config.plugins[0], plugin);
    h.authorize("Bearer", "value"); h.authorize("QueryKey", "ignored");
    assert.equal(h.chosen().items.size, 1);
});

test("configuration parses a JSON string of security definition names", () => {
    const h = harness("Session", { token_storage_security_definitions: '["Bearer","QueryKey"]' });
    h.authorize("Bearer", "bearer-token");
    h.authorize("QueryKey", "query-token");
    assert.equal(h.chosen().items.size, 2);
    assert.ok(h.chosen().getItem(h.key("Bearer")));
    assert.ok(h.chosen().getItem(h.key("QueryKey")));
});

test("invalid security definition JSON disables token storage without evaluating it", () => {
    const config = { token_storage_cache_type: "Session", token_storage_security_definitions: '["Bearer",(globalThis.pwned=true)]' };
    configure(config, { location: { pathname: "/docs/index.html", href: "https://example.test/docs/index.html" } });
    assert.equal(config.plugins, undefined);
    assert.equal(globalThis.pwned, undefined);
});

test("index function parser retains async interceptors and their returned Promise", async () => {
    const fs = require("node:fs"), vm = require("node:vm");
    const html = fs.readFileSync(require("node:path").join(__dirname, "../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/index.html"), "utf8");
    const parser = html.match(/function parseFunction\(str\) \{[\s\S]*?\n        \}/)[0];
    const parse = vm.runInNewContext("(" + parser + ")");
    const interceptor = parse("async function(request) { request.changed = true; return request; }");
    const value = {};
    const result = interceptor(value);
    assert.equal(typeof result.then, "function");
    assert.equal(await result, value);
    assert.equal(value.changed, true);
});

test("index template embeds serialized configuration as object expressions", () => {
    const fs = require("node:fs"), path = require("node:path");
    const html = fs.readFileSync(path.join(__dirname, "../../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/index.html"), "utf8");
    assert.match(html, /var configObject = %\(ConfigObject\);/);
    assert.match(html, /var oauthConfigObject = %\(OAuthConfigObject\);/);
    assert.match(html, /var interceptors = %\(Interceptors\);/);
    assert.doesNotMatch(html, /JSON\.parse\('%\((?:ConfigObject|OAuthConfigObject|Interceptors)\)'\)/);
});
