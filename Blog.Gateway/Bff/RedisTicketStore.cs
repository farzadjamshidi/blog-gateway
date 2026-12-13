using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Distributed;

namespace Blog.Gateway.Bff;

// Keeps the auth ticket (incl. tokens) in Redis; the cookie only carries the session key.
public class RedisTicketStore(IDistributedCache cache) : ITicketStore
{
    public const string SessionKeyItem = "bff_session_key";
    private const string KeyPrefix = "bff-ticket:";

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.NewGuid().ToString("N");
        await RenewAsync(key, ticket);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        // Lets the token refresher update this same entry later.
        ticket.Properties.Items[SessionKeyItem] = key;
        var options = new DistributedCacheEntryOptions { AbsoluteExpiration = ticket.Properties.ExpiresUtc };
        return cache.SetAsync(KeyPrefix + key, TicketSerializer.Default.Serialize(ticket), options);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var bytes = await cache.GetAsync(KeyPrefix + key);
        return bytes == null ? null : TicketSerializer.Default.Deserialize(bytes);
    }

    public Task RemoveAsync(string key) => cache.RemoveAsync(KeyPrefix + key);
}
