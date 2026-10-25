using System;
using System.Collections.Generic;
using System.Linq;

namespace Bing.Swashbuckle.Core.Authorization;

internal enum SwaggerLoginResult { Success, InvalidCredentials, Throttled }

/// <summary>按可信 Request.RemoteIpAddress 限制失败尝试；状态仅归属当前应用实例。</summary>
internal sealed class SwaggerLoginLimiter
{
    private sealed class Attempt
    {
        public int Failures;
        public DateTimeOffset Expires;
    }
    private readonly Dictionary<string, Attempt> _clients = new(StringComparer.Ordinal);
    private readonly SwaggerAuthorizationOptions _options;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _gate = new();

    public SwaggerLoginLimiter(SwaggerExOptions options) : this(options.Authorization, () => DateTimeOffset.UtcNow) { }

    internal SwaggerLoginLimiter(SwaggerAuthorizationOptions options, Func<DateTimeOffset> utcNow)
    {
        if (options.LoginFailureLimit < 0 || options.LoginFailureWindow <= TimeSpan.Zero
            || options.LoginLockoutDuration <= TimeSpan.Zero || options.MaxTrackedLoginClients < 1)
            throw new ArgumentException("Swagger login limits require nonnegative attempts, positive durations and a positive client capacity.");
        _options = options;
        _utcNow = utcNow;
    }

    public SwaggerLoginResult Evaluate(string source, Func<bool> validateCredentials, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (_options.LoginFailureLimit == 0)
            return validateCredentials() ? SwaggerLoginResult.Success : SwaggerLoginResult.InvalidCredentials;
        lock (_gate)
        {
            var now = _utcNow();
            foreach (var key in _clients.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
                _clients.Remove(key);
            _clients.TryGetValue(source, out var attempt);
            if (attempt != null && attempt.Failures >= _options.LoginFailureLimit)
            {
                retryAfter = attempt.Expires - now;
                return SwaggerLoginResult.Throttled;
            }
            if (attempt == null && _clients.Count >= _options.MaxTrackedLoginClients)
            {
                retryAfter = _clients.Values.Min(item => item.Expires) - now;
                return SwaggerLoginResult.Throttled;
            }
            // 检查与记账位于同一临界区，避免并发请求突破失败次数限制。
            if (validateCredentials())
            {
                _clients.Remove(source);
                return SwaggerLoginResult.Success;
            }
            if (attempt == null) _clients[source] = attempt = new Attempt { Expires = now.Add(_options.LoginFailureWindow) };
            if (++attempt.Failures >= _options.LoginFailureLimit)
                attempt.Expires = now.Add(_options.LoginLockoutDuration);
            return SwaggerLoginResult.InvalidCredentials;
        }
    }
}
