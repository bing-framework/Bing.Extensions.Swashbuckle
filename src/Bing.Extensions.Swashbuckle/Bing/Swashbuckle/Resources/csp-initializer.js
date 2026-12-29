(function () {
    'use strict';

    function lastModifiedPlugin() {
        return {
            components: {
                Operation: function (Original) {
                    return function (props) {
                        var operation = props.operation;
                        if (operation) {
                            var modified = operation.get('x-lastModified');
                            var author = operation.get('x-author');
                            var suffix = (modified ? '🕒 ' + modified + ' ' : '') + (author ? '👤 ' + author : '');
                            if (suffix) props = Object.assign({}, props, {
                                operation: operation.set('summary', (operation.get('summary') || '') + ' — ' + suffix)
                            });
                        }
                        return Original(props);
                    };
                }
            }
        };
    }

    function cookieValue(name) {
        var parts = document.cookie.split('; ');
        for (var i = 0; i < parts.length; i++) {
            var pair = parts[i].split('=');
            if (pair.length !== 2) continue;
            try { if (decodeURIComponent(pair[0]) === name) return decodeURIComponent(pair[1]); }
            catch (_) { /* 与无关的损坏 Cookie 隔离。 */ }
        }
        return null;
    }

    function configureLogout(config) {
        window.swagger_config = config;
        if (!config.customAuth) return;
        var button = document.createElement('button');
        button.className = 'btn swagger-logout';
        button.textContent = '退出';
        button.addEventListener('click', function () {
            // 使用同源确认页，让浏览器执行正常的防伪表单流程。
            window.location.assign(config.logoutUrl);
        });
        function append() {
            var topbar = document.querySelector('.topbar-wrapper');
            if (!topbar) return false;
            topbar.appendChild(button);
            return true;
        }
        if (!append()) {
            var observer = new MutationObserver(function () { if (append()) observer.disconnect(); });
            observer.observe(document.getElementById('swagger-ui'), { childList: true, subtree: true });
        }
    }

    window.addEventListener('load', function () {
        if (typeof SwaggerUIStandalonePreset !== 'undefined') return initialize();

        // 保留宿主配置的资源地址和 CSP nonce，仅在首次加载失败时重试一次。
        var original = document.getElementById('bing-swagger-preset');
        var retry = document.createElement('script');
        retry.src = original.src;
        if (original.nonce) retry.nonce = original.nonce;
        retry.onload = function () {
            if (typeof SwaggerUIStandalonePreset !== 'undefined') initialize();
            else showLoadError();
        };
        retry.onerror = showLoadError;
        document.head.appendChild(retry);
    });

    function showLoadError() {
        var container = document.getElementById('swagger-ui');
        container.setAttribute('role', 'alert');
        container.textContent = 'Swagger UI 预设脚本加载失败，请刷新页面重试。';
    }

    function initialize() {
        var carrier = document.getElementById('bing-swagger-config');
        var data = JSON.parse(carrier.textContent);
        carrier.remove();
        var config = data.config;
        if (Array.isArray(config.urls)) config.urls.forEach(function (item) {
            item.url = new URL(item.url, window.location.href).href;
        });
        if (!Object.prototype.hasOwnProperty.call(config, 'validatorUrl')) config.validatorUrl = null;
        if (!Object.prototype.hasOwnProperty.call(config, 'oauth2RedirectUrl'))
            config.oauth2RedirectUrl = new URL('oauth2-redirect.html', window.location.href).href;
        config.dom_id = '#swagger-ui';
        config.presets = [SwaggerUIBundle.presets.apis, SwaggerUIStandalonePreset];
        config.layout = 'StandaloneLayout';
        config.requestSnippetsEnabled = true;
        // 严格模式始终经过注册表检查；不能退回字符串函数/插件求值。
        if (!config.bing_registered_callbacks) config.bing_registered_callbacks = {};
        BingSwaggerCallbacks(config, data.interceptors, window);
        if (!config.requestInterceptor) config.requestInterceptor = function (request) {
            var token = cookieValue('X-CSRF-TOKEN');
            if (token != null) request.headers['X-CSRF-TOKEN'] = token;
            return request;
        };
        var defaults = SwaggerUIBundle.plugins && SwaggerUIBundle.plugins.DownloadUrl ? [SwaggerUIBundle.plugins.DownloadUrl] : [];
        config.plugins = defaults.concat(config.plugins || [], [lastModifiedPlugin]);
        BingSwaggerAuthorization(config, window);
        var ui = SwaggerUIBundle(config);
        ui.initOAuth(data.oauth);
        configureLogout(config);
        window.ui = ui;
    }
}());
