using EcoBO.DTO.Donation;

namespace EcoService.Interfaces;

public interface IPaymentIdempotencyStore
{
    Task<DonationResponse> GetOrCreateAsync(
        string idempotencyKey,
        string payloadFingerprint,
        Func<CancellationToken, Task<DonationResponse>> factory,
        CancellationToken cancellationToken = default);
}
