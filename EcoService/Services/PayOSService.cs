using System.Security.Cryptography;
using System.Text;
using EcoBO.Common;
using EcoBO.DTO.Donation;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoBO.Options;
using EcoRepository.Interfaces;
using EcoService.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Net.payOS;
using Net.payOS.Types;

namespace EcoService.Services;

public class PayOSService : IPayOSService
{
    private static long _lastOrderCode;

    private readonly PayOS _client;
    private readonly PayOSOptions _settings;
    private readonly ITransactionHistoryRepository _transactionRepo;
    private readonly IPaymentIdempotencyStore _idempotencyStore;
    private readonly ILogger<PayOSService> _logger;
    private readonly Func<PaymentData, CancellationToken, Task<CreatePaymentResult>> _createPaymentLinkAsync;

    [ActivatorUtilitiesConstructor]
    public PayOSService(
        IOptions<PayOSOptions> options,
        ITransactionHistoryRepository transactionRepo,
        IPaymentIdempotencyStore idempotencyStore,
        ILogger<PayOSService> logger)
        : this(options, transactionRepo, idempotencyStore, logger, createPaymentLinkAsync: null)
    {
    }

    public PayOSService(
        IOptions<PayOSOptions> options,
        ITransactionHistoryRepository transactionRepo,
        IPaymentIdempotencyStore idempotencyStore,
        ILogger<PayOSService> logger,
        Func<PaymentData, CancellationToken, Task<CreatePaymentResult>>? createPaymentLinkAsync)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transactionRepo);
        ArgumentNullException.ThrowIfNull(idempotencyStore);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = options.Value;
        _client = string.IsNullOrWhiteSpace(_settings.PartnerCode)
            ? new PayOS(_settings.ClientId, _settings.ApiKey, _settings.ChecksumKey)
            : new PayOS(_settings.ClientId, _settings.ApiKey, _settings.ChecksumKey, _settings.PartnerCode);
        _transactionRepo = transactionRepo;
        _idempotencyStore = idempotencyStore;
        _logger = logger;
        _createPaymentLinkAsync = createPaymentLinkAsync
            ?? ((paymentData, _) => _client.createPaymentLink(paymentData));
    }

    public async Task<DonationResponse> CreateDonationPaymentAsync(
        DonationRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Amount <= 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.DONATION_INVALID_AMOUNT,
                "Donation amount must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_REQUIRED,
                "The Idempotency-Key header is required.");
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(request.Description)
            ? "Donation"
            : request.Description.Trim();
        var fingerprint = ComputePayloadFingerprint(request.Amount, normalizedDescription);

        return await _idempotencyStore.GetOrCreateAsync(
            idempotencyKey,
            fingerprint,
            async ct =>
            {
                var orderCode = GenerateOrderCode();
                var items = new List<ItemData>
                {
                    new ItemData("Donation", 1, request.Amount)
                };

                var paymentData = new PaymentData(
                    orderCode,
                    request.Amount,
                    normalizedDescription,
                    items,
                    _settings.CancelUrl,
                    _settings.ReturnUrl);

                CreatePaymentResult result;
                try
                {
                    result = await _createPaymentLinkAsync(paymentData, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Failed to create PayOS payment link for OrderCode {OrderCode}.", orderCode);
                    throw new ExternalServiceException(
                        ErrorCodes.PAYMENT_CREATION_FAILED,
                        "Failed to create payment link with payment provider.",
                        ex);
                }

                var transaction = new Transactionhistory
                {
                    Id = Guid.TryParse(result.paymentLinkId, out var parsedId) ? parsedId : Guid.NewGuid(),
                    Amount = request.Amount,
                    Status = "PENDING",
                    OrderCode = orderCode.ToString(),
                    Description = normalizedDescription,
                    CreatedAt = DateTime.UtcNow
                };

                await _transactionRepo.AddTransactionAsync(transaction).ConfigureAwait(false);

                return new DonationResponse
                {
                    PaymentLinkId = result.paymentLinkId,
                    CheckoutUrl = result.checkoutUrl,
                    Description = normalizedDescription,
                    Status = "PENDING",
                    OrderCode = result.orderCode.ToString()
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<PaymentLinkInformation> GetPaymentInfoAsync(long oderCode)
    {
        return await _client.getPaymentLinkInformation(oderCode).ConfigureAwait(false);
    }

    public async Task<IEnumerable<DonationHistoryDto>> GetPublicDonationHistoryAsync()
    {
        var transactions = await _transactionRepo.GetSuccessTransactionsAsync().ConfigureAwait(false);

        return transactions.Select(t => new DonationHistoryDto
        {
            Amount = t.Amount,
            Description = t.Description,
            OrderCode = t.OrderCode,
            PaidAt = t.DateTrade
        }).ToList();
    }

    public async Task VerifyAndProcessWebhook(WebhookType? webhookBody, CancellationToken cancellationToken = default)
    {
        if (webhookBody is null || webhookBody.data is null || string.IsNullOrWhiteSpace(webhookBody.signature))
        {
            _logger.LogWarning("Rejected PayOS webhook due to missing payload or signature.");
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE,
                "Invalid or missing PayOS webhook signature.");
        }

        WebhookData verifiedData;
        try
        {
            verifiedData = _client.verifyPaymentWebhookData(webhookBody);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Rejected PayOS webhook due to invalid HMAC signature for OrderCode {OrderCode}.",
                webhookBody.data.orderCode);
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE,
                "Invalid PayOS webhook signature.");
        }

        // TODO(BE-06): persist raw webhook JSONB payload in payments.webhook_events
        _logger.LogInformation(
            "Verified PayOS webhook for OrderCode {OrderCode}, Code {Code}, Amount {Amount}, Reference {Reference}.",
            verifiedData.orderCode,
            verifiedData.code,
            verifiedData.amount,
            verifiedData.reference);

        var orderCodeStr = verifiedData.orderCode.ToString();
        var transaction = await _transactionRepo.GetByOrderCodeAsync(orderCodeStr).ConfigureAwait(false);

        if (transaction is null)
        {
            _logger.LogWarning(
                "Ignoring PayOS webhook for unknown OrderCode {OrderCode}.",
                orderCodeStr);
            return;
        }

        if (string.Equals(transaction.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(
                "Ignoring duplicate PayOS webhook for already PAID OrderCode {OrderCode}.",
                orderCodeStr);
            return;
        }

        if (!string.Equals(verifiedData.code, "00", StringComparison.Ordinal))
        {
            _logger.LogInformation(
                "Ignoring non-success PayOS webhook for OrderCode {OrderCode} with Code {Code}.",
                orderCodeStr,
                verifiedData.code);
            return;
        }

        if (transaction.Amount is null
            || !double.IsFinite(transaction.Amount.Value)
            || Math.Abs(transaction.Amount.Value - verifiedData.amount) > 0.01)
        {
            _logger.LogWarning(
                "Rejected PayOS webhook due to amount mismatch for OrderCode {OrderCode}. Expected {ExpectedAmount}, received {ReceivedAmount}.",
                orderCodeStr,
                transaction.Amount,
                verifiedData.amount);
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_WEBHOOK_AMOUNT_MISMATCH,
                "Webhook payment amount does not match recorded transaction amount.");
        }

        var paidAtUtc = DateTime.UtcNow;
        var rowsAffected = await _transactionRepo
            .TryMarkAsPaidAsync(orderCodeStr, paidAtUtc, cancellationToken)
            .ConfigureAwait(false);

        if (rowsAffected == 0)
        {
            _logger.LogInformation(
                "Concurrent duplicate PayOS webhook acknowledged without update for OrderCode {OrderCode}.",
                orderCodeStr);
        }
    }

    private static long GenerateOrderCode()
    {
        while (true)
        {
            var current = Interlocked.Read(ref _lastOrderCode);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var next = nowMs > current ? nowMs : current + 1;

            if (Interlocked.CompareExchange(ref _lastOrderCode, next, current) == current)
            {
                return next;
            }
        }
    }

    private static string ComputePayloadFingerprint(int amount, string normalizedDescription)
    {
        var payload = $"{amount}|{normalizedDescription}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hashBytes);
    }
}
