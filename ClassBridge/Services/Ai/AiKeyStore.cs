using System.Security.Cryptography;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClassBridge.Services.Ai;

// The OpenRouter key every AI feature uses. An admin can save one in the admin
// panel (stored encrypted); without it, the key from configuration is used.
// It is read for every AI request, so a change applies at once.
public sealed class AiKeyStore(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IDataProtectionProvider dataProtection,
    IOptions<OpenRouterOptions> options,
    ILogger<AiKeyStore> logger)
{
    private IDataProtector Protector => dataProtection.CreateProtector("ClassBridge.AiKey");

    private string? ConfiguredKey =>
        string.IsNullOrWhiteSpace(options.Value.ApiKey) ? null : options.Value.ApiKey.Trim();

    // Null when no key is set anywhere.
    public async Task<string?> GetKeyAsync(CancellationToken cancellationToken = default)
    {
        var row = await ReadAsync(cancellationToken);
        return Unprotect(row?.AiApiKeyProtected) ?? ConfiguredKey;
    }

    // What the admin page shows. Only the last characters of a key leave the server.
    public async Task<AdminAiSettings> DescribeAsync(CancellationToken cancellationToken = default)
    {
        var row = await ReadAsync(cancellationToken);
        var saved = Unprotect(row?.AiApiKeyProtected);
        var inUse = saved ?? ConfiguredKey;

        return new AdminAiSettings
        {
            AssistantEnabled = row?.AiAssistantDisabled != true,
            KeyInUse = saved is not null ? AiKeySource.Saved
                : inUse is not null ? AiKeySource.Configuration
                : AiKeySource.None,
            HasSavedKey = row?.AiApiKeyProtected is not null,
            KeyEnding = inUse is { Length: >= 12 } ? inUse[^4..] : null,
            UpdatedAtUtc = row?.AiApiKeyUpdatedAtUtc is { } updated
                ? DateTime.SpecifyKind(updated, DateTimeKind.Utc)
                : null
        };
    }

    public async Task SaveAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var settings = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
        if (settings is null)
        {
            settings = new PlatformSettings { Id = 1, PlatformFeePercent = PlatformFees.DefaultPercent };
            db.PlatformSettings.Add(settings);
        }

        settings.AiApiKeyProtected = Protector.Protect(key);
        settings.AiApiKeyUpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    // False when there was no saved key to remove.
    public async Task<bool> RemoveAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var settings = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
        if (settings?.AiApiKeyProtected is null) return false;

        settings.AiApiKeyProtected = null;
        settings.AiApiKeyUpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<PlatformSettings?> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.PlatformSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
    }

    // A key saved under encryption keys this server no longer has cannot be read.
    private string? Unprotect(string? value)
    {
        if (value is null) return null;
        try
        {
            return Protector.Unprotect(value);
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "The saved AI key cannot be decrypted; using the key from configuration.");
            return null;
        }
    }
}
