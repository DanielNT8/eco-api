using EcoBO.Common;
using EcoBO.DTO.Donation;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoRepository.Repositories;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Net.payOS.Types;


namespace EcoAPI.Controllers
{
    [ApiController]
    [Route("api/donations")]
    public class DonationController : ControllerBase
    {
        private readonly IPayOSService _payOSService;
        private readonly ILogger<DonationController> _logger;

        public DonationController(IPayOSService payOSService, ILogger<DonationController> logger)
        {
            _payOSService = payOSService;
            _logger = logger;
        }


        [HttpPost]
        [ProducesResponseType(typeof(DonationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> Donation([FromBody] DonationRequest req)
        {
            if (req.Amount <= 0)
                throw new BusinessRuleException(ErrorCodes.DONATION_INVALID_AMOUNT, "Donation amount must be greater than zero.");

            try
            {
                string cancelUrl = "https://www.eco.info.vn/";
                string returnUrl = "https://www.eco.info.vn/";

                var result = await _payOSService.CreatePaymentLinkAsync(
                    req.Amount, req.Description, cancelUrl, returnUrl);

                var response = new DonationResponse
                {
                    PaymentLinkId = result.paymentLinkId,
                    CheckoutUrl = result.checkoutUrl,
                    Description = req.Description ?? "Donation",
                    Status = "PENDING",
                    OrderCode = result.orderCode.ToString()
                };

                return Ok(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create PayOS payment link.");
                throw new ExternalServiceException(
                    ErrorCodes.PAYMENT_CREATION_FAILED,
                    "Failed to create payment link with payment provider.",
                    ex);
            }
        }

        // 2. Webhook nhận dữ liệu từ PayOS (Tự động chạy ngầm)
        [HttpPost("webhook")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> PayOSWebhook([FromBody] WebhookType webhookBody)
        {
            try
            {
                await _payOSService.VerifyAndProcessWebhook(webhookBody);
                return Ok(new { message = "Webhook processed successfully" });
            }
            catch (Exception ex)
            {
                // Log lỗi ở đây để debug
                Console.WriteLine($"Webhook Error: {ex.Message}");
                return BadRequest(new { message = ex.Message });
            }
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

    }
}
