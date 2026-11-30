using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Infrastructure.Settings;

/// <summary>
/// Settings (step B7e): platform keys (<see cref="SettingKeys.PlatformOnly"/>) live in system_settings only; every other key is read from the
/// tenant's own row (tenant_settings), else the platform's row (the default of every tenant — the values stored before tenants), else the
/// caller's default, and written to the tenant's row.
/// </summary>
public sealed class SettingsService(IAppDbContext db, IMemoryCache cache, ICurrentUser currentUser, TimeProvider clock) : ISettingsService
{
    private const string PlatformCacheKey = "settings:platform";
    private string TenantCacheKey => $"settings:tenant:{db.TenantId:N}";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<T> GetAsync<T>(string key, T defaultValue, CancellationToken ct = default)
    {
        var all = await GetAllAsync(ct);
        if (!all.TryGetValue(key, out var json)) return defaultValue;
        try { return JsonSerializer.Deserialize<T>(json, Json) ?? defaultValue; }
        catch (JsonException) { return defaultValue; }
    }

    public async Task SetAsync<T>(string key, T value, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, Json);
        var now = clock.GetUtcNow().UtcDateTime;
        if (SettingKeys.PlatformOnly.Contains(key))
        {
            var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
            if (row is null) db.SystemSettings.Add(row = new SystemSetting { Key = key });
            (row.ValueJson, row.UpdatedAt, row.UpdatedBy) = (json, now, currentUser.UserId);
            await db.SaveChangesAsync(ct);
            cache.Remove(PlatformCacheKey);
            return;
        }
        var own = await db.TenantSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (own is null) db.TenantSettings.Add(own = new TenantSetting { Key = key });
        (own.ValueJson, own.UpdatedAt, own.UpdatedBy) = (json, now, currentUser.UserId);
        await db.SaveChangesAsync(ct);
        cache.Remove(TenantCacheKey);
    }

    public async Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        if (!cache.TryGetValue(PlatformCacheKey, out Dictionary<string, string>? platform) || platform is null)
        {
            platform = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.ValueJson, ct);
            cache.Set(PlatformCacheKey, platform, TimeSpan.FromSeconds(60));
        }
        var tenantKey = TenantCacheKey;
        if (!cache.TryGetValue(tenantKey, out Dictionary<string, string>? own) || own is null)
        {
            own = await db.TenantSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.ValueJson, ct);
            cache.Set(tenantKey, own, TimeSpan.FromSeconds(60));
        }
        var merged = new Dictionary<string, string>(platform);
        foreach (var (key, json) in own)
            if (!SettingKeys.PlatformOnly.Contains(key)) merged[key] = json;
        return merged;
    }
}
