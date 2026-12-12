/* Swagger UI 授权状态持久化；v3 默认按文档隔离，不迁移旧凭据。 */
(function (root, factory) {
    if (typeof module === "object" && module.exports) module.exports = factory;
    else root.BingSwaggerAuthorization = factory;
}(typeof window === "undefined" ? globalThis : window, function configureAuthorizationStorage(config, browser) {
    const mode = config.token_storage_cache_type;
    let configuredNames = config.token_storage_security_definitions || [config.token_storage_security_definition];
    if (typeof configuredNames === "string") {
        try { configuredNames = JSON.parse(configuredNames); } catch (_) { configuredNames = []; }
    }
    const names = Array.isArray(configuredNames)
        ? [...new Set(configuredNames.filter(name => typeof name === "string" && name))]
        : [];
    if (!names.length || (mode !== "Session" && mode !== "Local")) return;
    config.persistAuthorization = false;
    const uiPath = browser.location.pathname.replace(/index\.html$/, "");
    const keyPrefix = "bing.swagger.authorization.v3:";
    let system, activeDocument, ready = false, suppress = 0, generation = 0;
    const oauthOrigins = new WeakMap();
    const logoutVersions = new Map();
    function storage() { return mode === "Session" ? browser.sessionStorage : browser.localStorage; }
    function plain(value) { return value && typeof value.toJS === "function" ? value.toJS() : value; }
    function normalize(url) {
        if (!url) return null;
        try {
            const result = new URL(url, browser.location.href || "http://localhost" + browser.location.pathname);
            result.hash = "";
            return result.href;
        } catch (_) { return null; }
    }
    function documentUrl() {
        const selected = system.specSelectors.url && system.specSelectors.url();
        return normalize(selected || config.url);
    }
    function key(name) {
        return keyPrefix + JSON.stringify([uiPath, config.token_storage_share_documents ? "shared" : activeDocument, name]);
    }
    function definitions() { return plain(system.specSelectors.securityDefinitions()) || {}; }
    function isOAuth(schema) { return schema && (schema.type === "oauth2" || schema.type === "openIdConnect"); }
    function pick(value, fields) {
        const result = {};
        fields.forEach(field => { if (value && Object.prototype.hasOwnProperty.call(value, field)) result[field] = value[field]; });
        return result;
    }
    function savedAuthorization(auth, schema) {
        if (!isOAuth(schema)) return auth;
        // 仅保存恢复授权所需的状态；密码、客户端密钥、授权码和 PKCE verifier 不进入 Web Storage。
        const saved = pick(auth, ["name", "clientId", "scopes"]);
        saved.schema = pick(auth.schema, ["type", "flow", "authorizationUrl", "tokenUrl", "scopes", "flows", "openIdConnectUrl"]);
        saved.token = pick(auth.token, ["access_token", "token_type", "expires_in", "expires_at", "scope", "refresh_token", "id_token"]);
        return saved;
    }
    function scrubOAuthRecords() {
        try {
            const store = storage(), keys = Array.from({ length: store.length }, (_, index) => store.key(index));
            keys.forEach(recordKey => {
                if (!recordKey || !recordKey.startsWith(keyPrefix)) return;
                let scope;
                try { scope = JSON.parse(recordKey.slice(keyPrefix.length)); } catch (_) { return; }
                if (!Array.isArray(scope) || scope.length !== 3 || scope[0] !== uiPath || !names.includes(scope[2])) return;
                try {
                    const saved = JSON.parse(store.getItem(recordKey));
                    // 包括尚未切换到的文档；签名类型也可识别缺少 schema 的历史记录。
                    const type = saved && saved.signature && JSON.parse(saved.signature)[0];
                    if (saved && saved.auth && (isOAuth(saved.auth.schema) || isOAuth({ type }))) {
                        saved.auth = savedAuthorization(saved.auth, { type: type || saved.auth.schema.type });
                        store.setItem(recordKey, JSON.stringify(saved));
                    }
                } catch (_) { store.removeItem(recordKey); }
            });
        } catch (_) { /* 仅访问选定的存储；禁用存储不影响页面内授权。 */ }
    }
    function signature(schema) {
        const parts = [schema.type, schema.in || null, schema.name || null, schema.scheme || null,
            schema.openIdConnectUrl || null, schema.flows || null];
        // Swagger 2 将 OAuth flow 放在根级；其他方案保持已有 v3 记录的签名兼容。
        if (schema.type === "oauth2" && !schema.flows)
            parts.push(schema.flow || null, schema.authorizationUrl || null, schema.tokenUrl || null, schema.scopes || null);
        return JSON.stringify(parts);
    }
    function persist() {
        if (!ready || suppress || !activeDocument) return;
        try {
            const values = plain(system.authSelectors.authorized()) || {}, schemas = definitions();
            names.forEach(name => {
                if (values[name] && schemas[name]) storage().setItem(key(name), JSON.stringify({ signature: signature(schemas[name]), auth: savedAuthorization(values[name], schemas[name]) }));
                else storage().removeItem(key(name));
            });
        } catch (_) { /* 存储不可用时保留页面内授权。 */ }
    }
    function clearManaged(selectedNames = names) {
        const state = plain(system.authSelectors.authorized()) || {};
        const selected = selectedNames.filter(name => state[name]);
        if (!selected.length) return;
        suppress++;
        try { system.authActions.logout(selected); } finally { suppress--; }
    }
    function restore(selectedNames = names) {
        if (!ready || !activeDocument) return;
        suppress++;
        try {
            const schemas = definitions(), restored = {};
            selectedNames.forEach(name => {
                try {
                    const raw = storage().getItem(key(name)), saved = raw && JSON.parse(raw);
                    if (saved && schemas[name] && saved.signature === signature(schemas[name]) && saved.auth) {
                        if (isOAuth(schemas[name])) {
                            const auth = savedAuthorization(saved.auth, schemas[name]);
                            // OAuth2 使用独立动作；保留 UI 由 flows 展平的选中方案及标准 token 字段。
                            system.authActions.authorizeOauth2({ auth: Object.assign({}, auth, { name }), token: auth.token });
                        } else restored[name] = Object.assign({}, saved.auth, { name, schema: schemas[name] });
                    }
                    else if (raw) storage().removeItem(key(name));
                } catch (_) { /* 损坏的单条记录不影响其他方案。 */ }
            });
            if (Object.keys(restored).length) system.authActions.authorize(restored);
        } catch (_) { /* 禁用存储不影响 UI。 */ }
        finally { suppress--; }
    }
    function prepare(url) {
        const next = normalize(url);
        if (next === activeDocument) return;
        ready = false;
        generation++;
        clearManaged();
        activeDocument = next;
    }
    function loaded() {
        const next = documentUrl();
        if (next !== activeDocument) prepare(next);
        else if (ready) clearManaged();
        ready = !!next;
        scrubOAuthRecords();
        restore();
    }
    function after(result, complete) {
        if (result && typeof result.then === "function") return result.then(value => { complete(); return value; });
        complete();
        return result;
    }
    function wrapAuth(original) {
        return function () {
            const epoch = generation, ignored = suppress > 0;
            return after(original.apply(this, arguments), () => {
                if (ignored) return;
                if (epoch !== generation) { clearManaged(); restore(); }
                else persist();
            });
        };
    }
    function rememberOAuth(auth) {
        if (auth && names.includes(auth.name) && !oauthOrigins.has(auth))
            oauthOrigins.set(auth, oauthEpoch(auth.name));
    }
    function oauthEpoch(name) { return { document: generation, logout: logoutVersions.get(name) || 0 }; }
    function currentOAuth(origin, name) {
        return origin.document === generation && origin.logout === (logoutVersions.get(name) || 0);
    }
    function wrapLogout(original) {
        const logout = wrapAuth(original);
        return function (selectedNames) {
            if (!suppress) (selectedNames || []).filter(name => names.includes(name)).forEach(name => {
                // 即使 token 请求还未产生授权状态，显式退出也必须使该请求失效。
                logoutVersions.set(name, (logoutVersions.get(name) || 0) + 1);
                try { if (activeDocument) storage().removeItem(key(name)); } catch (_) {}
            });
            return logout.apply(this, arguments);
        };
    }
    function wrapOAuth(original) {
        const authorize = wrapAuth(original);
        return function (payload) {
            const name = payload && payload.auth && payload.auth.name;
            if (!names.includes(name)) return authorize.apply(this, arguments);
            const ignored = suppress > 0, origin = oauthOrigins.get(payload.auth) || oauthEpoch(name);
            // token 请求/弹窗完成可能晚于退出或文档切换，不能重新授权。
            if (!currentOAuth(origin, name)) return;
            return after(original.apply(this, arguments), () => {
                // 宿主异步包装也可能在退出后才修改状态；仅回滚该方案，不影响其他授权。
                if (!currentOAuth(origin, name)) { clearManaged([name]); restore([name]); }
                else if (!ignored) persist();
            });
        };
    }
    scrubOAuthRecords();
    config.plugins = (config.plugins || []).concat(function (swaggerSystem) {
        system = swaggerSystem;
        return { statePlugins: {
            auth: { wrapActions: {
                authorize: wrapAuth, logout: wrapLogout, authorizeOauth2: wrapOAuth,
                authorizeRequest: original => function (payload) { rememberOAuth(payload && payload.auth); return original.apply(this, arguments); },
                authPopup: original => function (url, payload) { rememberOAuth(payload && payload.auth); return original.apply(this, arguments); }
            } },
            spec: { wrapActions: {
                updateUrl: original => function (url) { prepare(url); return original.apply(this, arguments); },
                updateJsonSpec: original => function () { return after(original.apply(this, arguments), loaded); }
            } }
        } };
    });
    const onComplete = config.onComplete;
    config.onComplete = function () {
        loaded();
        if (typeof onComplete === "function") return onComplete.apply(this, arguments);
    };
}));
