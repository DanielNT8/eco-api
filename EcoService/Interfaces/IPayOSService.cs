using EcoBO.DTO.Donation;
using Net.payOS.Types;

namespace EcoService.Interfaces;

public interface IPayOSService
{
    Task<DonationResponse> CreateDonationPaymentAsync(
        DonationRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentLinkInformation> GetPaymentInfoAsync(long paymentLinkId);
    Task<IEnumerable<DonationHistoryDto>> GetPublicDonationHistoryAsync();
    Task VerifyAndProcessWebhook(WebhookType? webhookBody, CancellationToken cancellationToken = default);
}
