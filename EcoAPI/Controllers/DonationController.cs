using System.Text.RegularExpressions;
using EcoBO.Common;
using EcoBO.DTO.Donation;
using EcoBO.Exceptions;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Net.payOS.Types;

namespace EcoAPI.Controllers;

[ApiController]
[Route("api/donations")]
public partial class DonationController : ControllerBase
{
    private readonly IPayOSService _payOSService;

    public DonationController(IPayOSService payOSService)
    {
        _payOSService = payOSService;
    }

    [HttpPost]
    [ProducesResponseType(typeof(DonationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Donation(
        [FromBody] DonationRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_REQUIRED,
                "The Idempotency-Key header is required.");
        }

        var normalizedKey = idempotencyKey.Trim();
        if (!IdempotencyKeyRegex().IsMatch(normalizedKey))
        {
            throw new BusinessRuleException(
                ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_INVALID,
                "The Idempotency-Key header must be 1 to 128 URL-safe ASCII characters.");
        }

        if (req.Amount <= 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.DONATION_INVALID_AMOUNT,
                "Donation amount must be greater than zero.");
        }

        var response = await _payOSService.CreateDonationPaymentAsync(req, normalizedKey, cancellationToken);
        return Ok(response);
    }

    [HttpPost("webhook")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> PayOSWebhook(
        [FromBody] WebhookType? webhookBody,
        CancellationToken cancellationToken)
    {
        await _payOSService.VerifyAndProcessWebhook(webhookBody, cancellationToken);
        return Ok(new { status = "processed" });
    }

    [HttpGet("{oderCode}")]
    [ProducesResponseType(typeof(PaymentLinkInformation), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPaymentInfo(long oderCode)
    {
        var info = await _payOSService.GetPaymentInfoAsync(oderCode);
        return Ok(info);
    }

    [HttpGet("history")]
    [ProducesResponseType(typeof(IEnumerable<DonationHistoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetPublicDonationHistory()
    {
        var result = await _payOSService.GetPublicDonationHistoryAsync();
        return Ok(result);
    }

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdempotencyKeyRegex();
}
