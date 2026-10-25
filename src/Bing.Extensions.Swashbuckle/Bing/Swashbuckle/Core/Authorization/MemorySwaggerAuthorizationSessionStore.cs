using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>应用实例内的会话存储；重启及退出后旧票据不再有效。</summary>
internal sealed class MemorySwaggerAuthorizationSessionStore : ISwaggerAuthorizationSessionStore, IDisposable
{
    private readonly MemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var bytes = new byte[32];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
        var key = Convert.ToBase64String(bytes);
        await RenewAsync(key, ticket).ConfigureAwait(false);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var expires = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow;
        if (expires <= DateTimeOffset.UtcNow) _cache.Remove(key);
        else _cache.Set(key, TicketSerializer.Default.Serialize(ticket), expires);
        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket> RetrieveAsync(string key)
    {
        var data = _cache.Get<byte[]>(key);
        var ticket = data == null ? null : TicketSerializer.Default.Deserialize(data);
        if (ticket?.Properties.ExpiresUtc <= DateTimeOffset.UtcNow)
        {
            _cache.Remove(key);
            ticket = null;
        }
        return Task.FromResult(ticket);
    }

    public Task RemoveAsync(string key) { _cache.Remove(key); return Task.CompletedTask; }
    public void Dispose() => _cache.Dispose();
}
