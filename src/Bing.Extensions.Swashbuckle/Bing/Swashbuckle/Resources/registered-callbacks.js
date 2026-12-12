(function (root, factory) {
    var configure = factory();
    if (typeof module === 'object' && module.exports) module.exports = configure;
    else root.BingSwaggerCallbacks = configure;
}(typeof window !== 'undefined' ? window : this, function () {
    'use strict';
    return function (config, interceptors, runtime) {
        var names = config.bing_registered_callbacks;
        if (!names) return;
        if (typeof names === 'string') names = JSON.parse(names);
        var registry = runtime.BingSwaggerCallbackRegistry || Object.create(null);
        function resolve(name) {
            if (!Object.prototype.hasOwnProperty.call(registry, name) || typeof registry[name] !== 'function')
                throw new Error('Swagger callback is not registered: ' + name);
            return registry[name];
        }
        ['requestInterceptor', 'responseInterceptor', 'onComplete'].forEach(function (key) {
            if (names[key]) config[key] = resolve(names[key]);
            else if (typeof config[key] === 'string' || (key === 'requestInterceptor' && interceptors.RequestInterceptorFunction) ||
                (key === 'responseInterceptor' && interceptors.ResponseInterceptorFunction))
                throw new Error('String callbacks are disabled; register ' + key + ' explicitly.');
        });
        if ((config.plugins || []).some(function (plugin) { return typeof plugin === 'string'; }))
            throw new Error('String plugins are disabled; register plugins explicitly.');
        config.plugins = (config.plugins || []).concat((names.plugins || []).map(resolve));
    };
}));
