using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>
/// 基于分布式缓存的绝对过期会话参考实现。各实例须共享缓存、键前缀和 Data Protection 应用名/密钥。
/// 会话不可续期，RenewAsync 不改写票据，从而避免并发续期复活已退出会话。
/// </summary>
public sealed class DistributedSwaggerAuthorizationSessionStore : ISwaggerAuthorizationSessionStore
{
    private readonly IDistributedCache _cache;
    private readonly IDataProtector _protector;
    private readonly string _prefix;

    /// <summary>创建隔离的共享票据存储；prefix 应为部署应用唯一值。</summary>
    public DistributedSwaggerAuthorizationSessionStore(IDistributedCache cache, IDataProtectionProvider protection, string prefix)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        if (protection == null) throw new ArgumentNullException(nameof(protection));
        if (string.IsNullOrWhiteSpace(prefix)) throw new ArgumentException("An application-specific cache prefix is required.", nameof(prefix));
        _prefix = prefix + ":";
        _protector = protection.CreateProtector("Bing.Swashbuckle.DistributedTicket.v1", prefix);
    }

    /// <inheritdoc />
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        if (ticket == null) throw new ArgumentNullException(nameof(ticket));
        var expires = ticket.Properties.ExpiresUtc;
        if (!expires.HasValue || expires <= DateTimeOffset.UtcNow)
            throw new ArgumentException("A future absolute ticket expiration is required.", nameof(ticket));
        var bytes = new byte[32];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
        var key = Convert.ToBase64String(bytes);
        await _cache.SetAsync(_prefix + key, _protector.Protect(TicketSerializer.Default.Serialize(ticket)),
            new DistributedCacheEntryOptions { AbsoluteExpiration = expires }).ConfigureAwait(false);
        return key;
    }

    /// <summary>绝对过期会话不更新或延长，退出后也不会被并发 Renew 复活。</summary>
    public Task RenewAsync(string key, AuthenticationTicket ticket) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task<AuthenticationTicket> RetrieveAsync(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var data = await _cache.GetAsync(_prefix + key).ConfigureAwait(false);
        if (data == null) return null;
        AuthenticationTicket ticket;
        try { ticket = TicketSerializer.Default.Deserialize(_protector.Unprotect(data)); }
        catch (CryptographicException) { return null; }
        if (ticket?.Properties.ExpiresUtc == null || ticket.Properties.ExpiresUtc <= DateTimeOffset.UtcNow)
        {
            await RemoveAsync(key).ConfigureAwait(false);
            return null;
        }
        return ticket;
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key) => _cache.RemoveAsync(_prefix + key);
}
