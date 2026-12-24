using System.Security.Cryptography;
using System.Text;
using EcoBO.Common;
using EcoBO.DTO.Donation;
using EcoBO.Exceptions;
using EcoService.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace EcoAPI.Infrastructure;

// TODO(BE-06): migrate idempotency persistence from IMemoryCache to payments.payment_intents UNIQUE(idempotency_key)
public sealed class MemoryPaymentIdempotencyStore : IPaymentIdempotencyStore, IDisposable
{
    private const int StripeCount = 256;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);

    private readonly IMemoryCache _cache;
    private readonly SemaphoreSlim[] _stripes;

    public MemoryPaymentIdempotencyStore(IMemoryCache cache)
    {
        _cache = cache;
        _stripes = new SemaphoreSlim[StripeCount];
        for (var i = 0; i < StripeCount; i++)
        {
            _stripes[i] = new SemaphoreSlim(1, 1);
        }
    }

    public async Task<DonationResponse> GetOrCreateAsync(
        string idempotencyKey,
        string payloadFingerprint,
        Func<CancellationToken, Task<DonationResponse>> factory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadFingerprint);
        ArgumentNullException.ThrowIfNull(factory);

        var normalizedKey = idempotencyKey.Trim();
        var cacheKey = GetCacheKey(normalizedKey);

        if (_cache.TryGetValue(cacheKey, out IdempotencyEntry? cached) && cached is not null)
        {
            return ResolveCachedOrThrow(cached, payloadFingerprint);
        }

        var stripeLock = _stripes[GetStripeIndex(normalizedKey)];
        await stripeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(cacheKey, out cached) && cached is not null)
            {
                return ResolveCachedOrThrow(cached, payloadFingerprint);
            }

            var response = await factory(cancellationToken).ConfigureAwait(false);

            _cache.Set(
                cacheKey,
                new IdempotencyEntry(payloadFingerprint, response),
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = CacheTtl
                });

            return response;
        }
        finally
        {
            stripeLock.Release();
        }
    }

    public void Dispose()
    {
        foreach (var stripe in _stripes)
        {
            stripe.Dispose();
        }
    }

    private static DonationResponse ResolveCachedOrThrow(IdempotencyEntry cached, string payloadFingerprint)
    {
        if (!string.Equals(cached.Fingerprint, payloadFingerprint, StringComparison.Ordinal))
        {
            throw new ConflictException(
                ErrorCodes.PAYMENT_IDEMPOTENCY_CONFLICT,
                "This Idempotency-Key was already used with a different payment payload.");
        }

        return cached.Response;
    }

    private static string GetCacheKey(string normalizedKey) => $"payos:idempotency:{normalizedKey}";

    private static int GetStripeIndex(string normalizedKey)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(normalizedKey), hash);
        return hash[0] % StripeCount;
    }

    private sealed record IdempotencyEntry(string Fingerprint, DonationResponse Response);
}
