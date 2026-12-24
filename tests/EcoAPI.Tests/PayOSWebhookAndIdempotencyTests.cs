using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EcoAPI.Infrastructure;
using EcoAPI.Tests.Fixtures;
using EcoBO.Common;
using EcoBO.DTO.Dashboard;
using EcoBO.DTO.Donation;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoBO.Options;
using EcoRepository.Interfaces;
using EcoService.Interfaces;
using EcoService.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Net.payOS.Types;

namespace EcoAPI.Tests;

public sealed class PayOSWebhookAndIdempotencyTests : IClassFixture<EcoApiWebApplicationFactory>
{
    private readonly EcoApiWebApplicationFactory _factory;

    public PayOSWebhookAndIdempotencyTests(EcoApiWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // -------------------------------------------------------------------------
    // Unit Tests: Real PayOSService + Real Net.payOS HMAC Verification
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PayOSService_Unit_ValidHmacSignature_MarksPendingTransactionPaid_WithoutOverwritingAmount()
    {
        var repo = new FakeTransactionHistoryRepository();
        const long orderCode = 20260001;
        repo.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Plant trees",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });

        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        using var idempotencyStore = new MemoryPaymentIdempotencyStore(memoryCache);
        var service = CreateRealPayOSService(repo, idempotencyStore);

        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");

        await service.VerifyAndProcessWebhook(webhook);

        var updated = await repo.GetByOrderCodeAsync(orderCode.ToString());
        Assert.NotNull(updated);
        Assert.Equal("PAID", updated.Status);
        Assert.Equal(50000, updated.Amount);
        Assert.NotNull(updated.DateTrade);
        Assert.Equal(DateTimeKind.Utc, updated.DateTrade.Value.Kind);
        Assert.Equal(1, repo.MarkPaidAttemptCount);
        Assert.Equal(1, repo.MarkPaidSuccessCount);
    }

    [Fact]
    public async Task PayOSService_Unit_NullWebhookPayload_ThrowsInvalidSignature()
    {
        var repo = new FakeTransactionHistoryRepository();
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        using var idempotencyStore = new MemoryPaymentIdempotencyStore(memoryCache);
        var service = CreateRealPayOSService(repo, idempotencyStore);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.VerifyAndProcessWebhook(null));
        Assert.Equal(ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE, ex.ErrorCode);
    }

    [Fact]
    public async Task PayOSService_Unit_TamperedHmacSignature_ThrowsInvalidSignature()
    {
        var repo = new FakeTransactionHistoryRepository();
        const long orderCode = 20260002;
        repo.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Plant trees",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        using var idempotencyStore = new MemoryPaymentIdempotencyStore(memoryCache);
        var service = CreateRealPayOSService(repo, idempotencyStore);

        var valid = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");
        var tampered = valid with { signature = FlipFirstHexChar(valid.signature) };

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.VerifyAndProcessWebhook(tampered));
        Assert.Equal(ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE, ex.ErrorCode);

        var stored = await repo.GetByOrderCodeAsync(orderCode.ToString());
        Assert.Equal("PENDING", stored?.Status);
    }

    [Fact]
    public async Task PayOSService_Unit_CreateDonationPayment_PassesConfiguredReturnAndCancelUrls()
    {
        var repo = new FakeTransactionHistoryRepository();
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        using var idempotencyStore = new MemoryPaymentIdempotencyStore(memoryCache);

        PaymentData? capturedPaymentData = null;
        var service = CreateRealPayOSService(
            repo,
            idempotencyStore,
            (data, _) =>
            {
                capturedPaymentData = data;
                return Task.FromResult(CreateFakePaymentResult(data));
            });

        var response = await service.CreateDonationPaymentAsync(
            new DonationRequest { Amount = 100000, Description = "Clean ocean" },
            "unit-idem-key-1");

        Assert.NotNull(capturedPaymentData);
        Assert.Equal(EcoApiWebApplicationFactory.TestPayOSReturnUrl, capturedPaymentData.returnUrl);
        Assert.Equal(EcoApiWebApplicationFactory.TestPayOSCancelUrl, capturedPaymentData.cancelUrl);
        Assert.DoesNotContain("eco.info.vn", capturedPaymentData.returnUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eco.info.vn", capturedPaymentData.cancelUrl, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("PENDING", response.Status);
        Assert.Equal("Clean ocean", response.Description);
    }

    // -------------------------------------------------------------------------
    // Scenario 1: Missing signature / null payload -> 400 PAYMENT_WEBHOOK_INVALID_SIGNATURE
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_MissingSignatureOrNullPayload_Returns400InvalidSignature()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        var missingSigPayload = new WebhookType(
            code: "00",
            desc: "success",
            success: true,
            data: CreateWebhookData(orderCode: 20260101, amount: 50000, code: "00"),
            signature: "");

        using var missingSigResponse = await client.PostAsJsonAsync("/api/donations/webhook", missingSigPayload);
        await AssertProblemDetailsAsync(
            missingSigResponse,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE);

        using var nullDataResponse = await client.PostAsJsonAsync("/api/donations/webhook", new
        {
            code = "00",
            desc = "success",
            success = true,
            data = (object?)null,
            signature = "abc123"
        });
        await AssertProblemDetailsAsync(
            nullDataResponse,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE);

        using var nullBodyContent = new StringContent("null", Encoding.UTF8, "application/json");
        using var nullBodyResponse = await client.PostAsync("/api/donations/webhook", nullBodyContent);
        await AssertProblemDetailsAsync(
            nullBodyResponse,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE);
    }

    // -------------------------------------------------------------------------
    // Scenario 2: Tampered HMAC signature -> 400 PAYMENT_WEBHOOK_INVALID_SIGNATURE (never 200)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_TamperedHmacSignature_Returns400InvalidSignature_Never200()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260102;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Eco donation",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        using var client = harness.CreateClient();

        var valid = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");
        var tamperedSignature = valid with { signature = FlipFirstHexChar(valid.signature) };

        using var response1 = await client.PostAsJsonAsync("/api/donations/webhook", tamperedSignature);
        Assert.NotEqual(HttpStatusCode.OK, response1.StatusCode);
        await AssertProblemDetailsAsync(
            response1,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE);

        var tamperedAmountWithOldSignature = valid with
        {
            data = CreateWebhookData(orderCode: orderCode, amount: 999999, code: "00")
        };

        using var response2 = await client.PostAsJsonAsync("/api/donations/webhook", tamperedAmountWithOldSignature);
        Assert.NotEqual(HttpStatusCode.OK, response2.StatusCode);
        await AssertProblemDetailsAsync(
            response2,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_INVALID_SIGNATURE);

        var stored = await harness.Repository.GetByOrderCodeAsync(orderCode.ToString());
        Assert.Equal("PENDING", stored?.Status);
    }

    // -------------------------------------------------------------------------
    // Scenario 3: Valid HMAC with unknown orderCode (including probe 123) -> 200 OK
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(123L)]
    [InlineData(999888777L)]
    public async Task PostWebhook_ValidHmacWithUnknownOrderCode_Returns200Ok(long unknownOrderCode)
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        var webhook = CreateSignedWebhook(orderCode: unknownOrderCode, amount: 2000, code: "00");

        using var response = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, harness.Repository.MarkPaidAttemptCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 4: Valid HMAC with duplicate webhook & concurrent race -> 200 OK, processed once
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_DuplicateDelivery_Returns200Ok_AndProcessesOnlyOnce()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260104;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Eco donation",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        using var client = harness.CreateClient();
        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");

        using var first = await client.PostAsJsonAsync("/api/donations/webhook", webhook);
        using var second = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, harness.Repository.MarkPaidAttemptCount);
        Assert.Equal(1, harness.Repository.MarkPaidSuccessCount);

        var stored = await harness.Repository.GetByOrderCodeAsync(orderCode.ToString());
        Assert.Equal("PAID", stored?.Status);
    }

    [Fact]
    public async Task PostWebhook_ConcurrentRace_TryMarkAsPaidReturnsZero_Returns200Ok_AndProcessesOnce()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260105;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Concurrent webhook",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        // Force TryMarkAsPaidAsync to return 0 on the call (simulating another worker winning the atomic UPDATE)
        harness.Repository.OnTryMarkAsPaid = (_, _, _) => Task.FromResult(0);

        using var client = harness.CreateClient();
        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");

        using var raceLoserResponse = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        Assert.Equal(HttpStatusCode.OK, raceLoserResponse.StatusCode);
        Assert.Equal(1, harness.Repository.MarkPaidAttemptCount);
        Assert.Equal(0, harness.Repository.MarkPaidSuccessCount);

        // Also verify real parallel race via Task.WhenAll with default atomic repository behavior
        const long parallelOrderCode = 20260106;
        harness.Repository.OnTryMarkAsPaid = null;
        harness.Repository.ResetCounters();
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = parallelOrderCode.ToString(),
            Amount = 75000,
            Description = "Parallel webhook",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        var parallelWebhook = CreateSignedWebhook(orderCode: parallelOrderCode, amount: 75000, code: "00");
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/donations/webhook", parallelWebhook)));

        foreach (var resp in responses)
        {
            using (resp)
            {
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }
        }

        Assert.Equal(1, harness.Repository.MarkPaidSuccessCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 5: Valid HMAC with code != "00" -> 200 OK, stays PENDING
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_ValidHmacWithNonSuccessCode_Returns200Ok_AndStaysPending()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260107;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Failed payment webhook",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        using var client = harness.CreateClient();
        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "01", desc: "cancelled");

        using var response = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, harness.Repository.MarkPaidAttemptCount);

        var stored = await harness.Repository.GetByOrderCodeAsync(orderCode.ToString());
        Assert.Equal("PENDING", stored?.Status);
    }

    // -------------------------------------------------------------------------
    // Scenario 6: Valid HMAC with mismatched amount -> 400 PAYMENT_WEBHOOK_AMOUNT_MISMATCH, stays PENDING, Amount unchanged
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_ValidHmacWithMismatchedAmount_Returns400AmountMismatch_AndLeavesAmountUnchanged()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260108;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "Amount check",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        using var client = harness.CreateClient();
        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 10000, code: "00");

        using var response = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        await AssertProblemDetailsAsync(
            response,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_WEBHOOK_AMOUNT_MISMATCH);

        Assert.Equal(0, harness.Repository.MarkPaidAttemptCount);

        var stored = await harness.Repository.GetByOrderCodeAsync(orderCode.ToString());
        Assert.NotNull(stored);
        Assert.Equal("PENDING", stored.Status);
        Assert.Equal(50000, stored.Amount);
    }

    // -------------------------------------------------------------------------
    // Scenario 7: DB exception during webhook -> 500 INTERNAL_SERVER_ERROR, zero ex.Message leak
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostWebhook_DbExceptionDuringProcessing_Returns500WithoutLeakingExceptionMessage()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        const long orderCode = 20260109;
        harness.Repository.Seed(new Transactionhistory
        {
            Id = Guid.NewGuid(),
            OrderCode = orderCode.ToString(),
            Amount = 50000,
            Description = "DB failure test",
            Status = "PENDING",
            CreatedAt = DateTime.UtcNow
        });

        const string sensitiveDbError = "FATAL: password authentication failed for user eco_prod_secret";
        harness.Repository.OnTryMarkAsPaid = (_, _, _) => throw new InvalidOperationException(sensitiveDbError);

        using var client = harness.CreateClient();
        var webhook = CreateSignedWebhook(orderCode: orderCode, amount: 50000, code: "00");

        using var response = await client.PostAsJsonAsync("/api/donations/webhook", webhook);

        var body = await AssertProblemDetailsAsync(
            response,
            HttpStatusCode.InternalServerError,
            ErrorCodes.INTERNAL_SERVER_ERROR);

        Assert.DoesNotContain(sensitiveDbError, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eco_prod_secret", body, StringComparison.OrdinalIgnoreCase);
    }

    // -------------------------------------------------------------------------
    // Scenario 8: POST /api/donations missing Idempotency-Key -> 400 PAYMENT_IDEMPOTENCY_KEY_REQUIRED
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostDonation_MissingOrBlankIdempotencyKey_Returns400KeyRequired()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        using var missingResponse = await client.PostAsJsonAsync(
            "/api/donations",
            new DonationRequest { Amount = 50000, Description = "Support Eco" });
        await AssertProblemDetailsAsync(
            missingResponse,
            HttpStatusCode.BadRequest,
            ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_REQUIRED);

        foreach (var blankKey in new[] { "", "   " })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
            {
                Content = JsonContent.Create(new DonationRequest { Amount = 50000, Description = "Support Eco" })
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", blankKey);

            using var blankResponse = await client.SendAsync(request);
            await AssertProblemDetailsAsync(
                blankResponse,
                HttpStatusCode.BadRequest,
                ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_REQUIRED);
        }

        Assert.Equal(0, harness.GatewayCallCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 9: POST /api/donations invalid Idempotency-Key -> 400 PAYMENT_IDEMPOTENCY_KEY_INVALID
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostDonation_InvalidIdempotencyKey_Returns400KeyInvalid()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        var invalidKeys = new[]
        {
            "key with spaces",
            new string('a', 129),
            "invalid@key!",
            "key/with/slash"
        };

        foreach (var invalidKey in invalidKeys)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
            {
                Content = JsonContent.Create(new DonationRequest { Amount = 50000, Description = "Support Eco" })
            };
            request.Headers.TryAddWithoutValidation("Idempotency-Key", invalidKey);

            using var response = await client.SendAsync(request);
            await AssertProblemDetailsAsync(
                response,
                HttpStatusCode.BadRequest,
                ErrorCodes.PAYMENT_IDEMPOTENCY_KEY_INVALID);
        }

        Assert.Equal(0, harness.GatewayCallCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 10: Same Idempotency-Key + identical payload (sequential & parallel) -> same response, 1 gateway call
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostDonation_SameIdempotencyKeyAndPayload_Sequential_ReturnsCachedResponseWithSingleGatewayCall()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        const string idempotencyKey = "idem-seq-2026-01";
        var payload = new DonationRequest { Amount = 50000, Description = "Plant bamboo" };

        var first = await SendDonationAsync(client, idempotencyKey, payload);
        var second = await SendDonationAsync(client, idempotencyKey, payload);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotNull(first.Body);
        Assert.NotNull(second.Body);

        Assert.Equal(first.Body.PaymentLinkId, second.Body.PaymentLinkId);
        Assert.Equal(first.Body.CheckoutUrl, second.Body.CheckoutUrl);
        Assert.Equal(first.Body.OrderCode, second.Body.OrderCode);
        Assert.Equal(first.Body.Description, second.Body.Description);
        Assert.Equal(first.Body.Status, second.Body.Status);

        Assert.Equal(1, harness.GatewayCallCount);
        Assert.Equal(1, harness.Repository.AddTransactionCount);
    }

    [Fact]
    public async Task PostDonation_SameIdempotencyKeyAndPayload_ConcurrentParallel_ReturnsSameResponseWithSingleGatewayCall()
    {
        var harness = new PayOSIntegrationHarness(_factory)
        {
            OnCreatePaymentLink = async (data, ct) =>
            {
                await Task.Delay(25, ct);
                return CreateFakePaymentResult(data);
            }
        };

        using var client = harness.CreateClient();
        const string idempotencyKey = "idem-concurrent-2026-01";
        var payload = new DonationRequest { Amount = 120000, Description = "Forest restoration" };

        var results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => SendDonationAsync(client, idempotencyKey, payload)));

        var firstBody = results[0].Body;
        Assert.NotNull(firstBody);

        foreach (var result in results)
        {
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            Assert.NotNull(result.Body);
            Assert.Equal(firstBody.PaymentLinkId, result.Body.PaymentLinkId);
            Assert.Equal(firstBody.CheckoutUrl, result.Body.CheckoutUrl);
            Assert.Equal(firstBody.OrderCode, result.Body.OrderCode);
        }

        Assert.Equal(1, harness.GatewayCallCount);
        Assert.Equal(1, harness.Repository.AddTransactionCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 11: Same Idempotency-Key + different payload -> 409 PAYMENT_IDEMPOTENCY_CONFLICT
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostDonation_SameIdempotencyKeyWithDifferentPayload_Returns409Conflict()
    {
        var harness = new PayOSIntegrationHarness(_factory);
        using var client = harness.CreateClient();

        const string idempotencyKey = "idem-conflict-2026-01";

        var first = await SendDonationAsync(
            client,
            idempotencyKey,
            new DonationRequest { Amount = 50000, Description = "Plant trees" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var amountConflictRequest = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
        {
            Content = JsonContent.Create(new DonationRequest { Amount = 75000, Description = "Plant trees" })
        };
        amountConflictRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        using var amountConflictResponse = await client.SendAsync(amountConflictRequest);
        await AssertProblemDetailsAsync(
            amountConflictResponse,
            HttpStatusCode.Conflict,
            ErrorCodes.PAYMENT_IDEMPOTENCY_CONFLICT);

        using var descriptionConflictRequest = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
        {
            Content = JsonContent.Create(new DonationRequest { Amount = 50000, Description = "Clean rivers" })
        };
        descriptionConflictRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        using var descriptionConflictResponse = await client.SendAsync(descriptionConflictRequest);
        await AssertProblemDetailsAsync(
            descriptionConflictResponse,
            HttpStatusCode.Conflict,
            ErrorCodes.PAYMENT_IDEMPOTENCY_CONFLICT);

        Assert.Equal(1, harness.GatewayCallCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 12: Failed gateway call is NOT cached -> subsequent retry with same key succeeds
    // -------------------------------------------------------------------------

    [Fact]
    public async Task PostDonation_FailedGatewayCallIsNotCached_RetryWithSameKeySucceeds()
    {
        var attempt = 0;
        var harness = new PayOSIntegrationHarness(_factory)
        {
            OnCreatePaymentLink = (data, _) =>
            {
                if (Interlocked.Increment(ref attempt) == 1)
                {
                    throw new HttpRequestException("Transient PayOS gateway failure");
                }

                return Task.FromResult(CreateFakePaymentResult(data));
            }
        };

        using var client = harness.CreateClient();
        const string idempotencyKey = "idem-retry-2026-01";
        var payload = new DonationRequest { Amount = 80000, Description = "Save mangroves" };

        using var failedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
        {
            Content = JsonContent.Create(payload)
        };
        failedRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        using var failedResponse = await client.SendAsync(failedRequest);
        await AssertProblemDetailsAsync(
            failedResponse,
            HttpStatusCode.BadGateway,
            ErrorCodes.PAYMENT_CREATION_FAILED);

        var retryResult = await SendDonationAsync(client, idempotencyKey, payload);
        Assert.Equal(HttpStatusCode.OK, retryResult.StatusCode);
        Assert.NotNull(retryResult.Body);
        Assert.Equal("PENDING", retryResult.Body.Status);

        Assert.Equal(2, harness.GatewayCallCount);
        Assert.Equal(1, harness.Repository.AddTransactionCount);
    }

    // -------------------------------------------------------------------------
    // Scenario 13: /openapi/v1.json documents Idempotency-Key header & 409 response
    // -------------------------------------------------------------------------

    [Fact]
    public async Task GetOpenApiDocument_DocumentsIdempotencyKeyHeaderAnd409ResponseOnDonations()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);

        var paths = doc.RootElement.GetProperty("paths");
        var postDonations = paths.GetProperty("/api/donations").GetProperty("post");

        var parameters = postDonations.GetProperty("parameters").EnumerateArray().ToList();
        Assert.Contains(parameters, p =>
            p.TryGetProperty("name", out var name) &&
            string.Equals(name.GetString(), "Idempotency-Key", StringComparison.Ordinal) &&
            p.TryGetProperty("in", out var location) &&
            string.Equals(location.GetString(), "header", StringComparison.Ordinal));

        var donationResponses = postDonations.GetProperty("responses");
        Assert.True(donationResponses.TryGetProperty("200", out _));
        Assert.True(donationResponses.TryGetProperty("400", out _));
        Assert.True(donationResponses.TryGetProperty("409", out _));

        var webhookResponses = paths
            .GetProperty("/api/donations/webhook")
            .GetProperty("post")
            .GetProperty("responses");
        Assert.True(webhookResponses.TryGetProperty("200", out _));
        Assert.True(webhookResponses.TryGetProperty("400", out _));
        Assert.True(webhookResponses.TryGetProperty("500", out _));
    }

    // -------------------------------------------------------------------------
    // Helpers & Test Doubles
    // -------------------------------------------------------------------------

    private static PayOSService CreateRealPayOSService(
        ITransactionHistoryRepository repo,
        IPaymentIdempotencyStore idempotencyStore,
        Func<PaymentData, CancellationToken, Task<CreatePaymentResult>>? createPaymentLinkAsync = null)
    {
        var options = Options.Create(new PayOSOptions
        {
            ClientId = EcoApiWebApplicationFactory.TestPayOSClientId,
            ApiKey = EcoApiWebApplicationFactory.TestPayOSApiKey,
            ChecksumKey = EcoApiWebApplicationFactory.TestPayOSChecksumKey,
            PartnerCode = "",
            ReturnUrl = EcoApiWebApplicationFactory.TestPayOSReturnUrl,
            CancelUrl = EcoApiWebApplicationFactory.TestPayOSCancelUrl
        });

        return new PayOSService(
            options,
            repo,
            idempotencyStore,
            NullLogger<PayOSService>.Instance,
            createPaymentLinkAsync ?? ((data, _) => Task.FromResult(CreateFakePaymentResult(data))));
    }

    private static CreatePaymentResult CreateFakePaymentResult(PaymentData data) =>
        new(
            bin: "970422",
            accountNumber: "0123456789",
            amount: data.amount,
            description: data.description,
            orderCode: data.orderCode,
            currency: "VND",
            paymentLinkId: Guid.NewGuid().ToString("N"),
            status: "PENDING",
            expiredAt: null,
            checkoutUrl: $"https://pay.eco.test/web/{data.orderCode}",
            qrCode: "000201010212");

    private static WebhookData CreateWebhookData(
        long orderCode,
        int amount,
        string code,
        string desc = "success") =>
        new(
            orderCode: orderCode,
            amount: amount,
            description: "Donation test",
            accountNumber: "0123456789",
            reference: $"REF{orderCode}",
            transactionDateTime: "2026-12-19 12:00:00",
            currency: "VND",
            paymentLinkId: $"link_{orderCode}",
            code: code,
            desc: desc,
            counterAccountBankId: "",
            counterAccountBankName: "",
            counterAccountName: "",
            counterAccountNumber: "",
            virtualAccountName: "",
            virtualAccountNumber: "");

    private static WebhookType CreateSignedWebhook(
        long orderCode,
        int amount,
        string code,
        string desc = "success")
    {
        var data = CreateWebhookData(orderCode, amount, code, desc);
        var signature = ComputePayOSSignature(data, EcoApiWebApplicationFactory.TestPayOSChecksumKey);
        return new WebhookType(
            code: code,
            desc: desc,
            success: string.Equals(code, "00", StringComparison.Ordinal),
            data: data,
            signature: signature);
    }

    private static string ComputePayOSSignature(WebhookData data, string checksumKey)
    {
        var sortedPairs = typeof(WebhookData)
            .GetProperties()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p =>
            {
                var raw = p.GetValue(data);
                var str = raw?.ToString() ?? string.Empty;
                if (string.Equals(str, "null", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(str, "undefined", StringComparison.OrdinalIgnoreCase))
                {
                    str = string.Empty;
                }

                return $"{p.Name}={str}";
            });

        var queryString = string.Join("&", sortedPairs);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(checksumKey));
        var hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(queryString));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static string FlipFirstHexChar(string signature)
    {
        if (string.IsNullOrEmpty(signature))
        {
            return "0";
        }

        var flipped = signature[0] == '0' ? '1' : '0';
        return $"{flipped}{signature[1..]}";
    }

    private static async Task<(HttpStatusCode StatusCode, DonationResponse? Body)> SendDonationAsync(
        HttpClient client,
        string idempotencyKey,
        DonationRequest payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/donations")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);

        using var response = await client.SendAsync(request);
        DonationResponse? body = null;
        if (response.IsSuccessStatusCode)
        {
            body = await response.Content.ReadFromJsonAsync<DonationResponse>();
        }

        return (response.StatusCode, body);
    }

    private static async Task<string> AssertProblemDetailsAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedErrorCode)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.Equal((int)expectedStatus, root.GetProperty("status").GetInt32());
        Assert.Equal(expectedErrorCode, root.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("detail").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));

        return body;
    }

    private sealed class PayOSIntegrationHarness
    {
        private readonly EcoApiWebApplicationFactory _baseFactory;
        private int _gatewayCallCount;

        public PayOSIntegrationHarness(EcoApiWebApplicationFactory baseFactory)
        {
            _baseFactory = baseFactory;
        }

        public FakeTransactionHistoryRepository Repository { get; } = new();

        public Func<PaymentData, CancellationToken, Task<CreatePaymentResult>>? OnCreatePaymentLink { get; set; }

        public int GatewayCallCount => Volatile.Read(ref _gatewayCallCount);

        public HttpClient CreateClient()
        {
            var customFactory = _baseFactory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<ITransactionHistoryRepository>();
                    services.AddSingleton<ITransactionHistoryRepository>(Repository);

                    services.RemoveAll<IPayOSService>();
                    services.AddScoped<IPayOSService>(sp => new PayOSService(
                        sp.GetRequiredService<IOptions<PayOSOptions>>(),
                        sp.GetRequiredService<ITransactionHistoryRepository>(),
                        sp.GetRequiredService<IPaymentIdempotencyStore>(),
                        sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PayOSService>>(),
                        (paymentData, ct) =>
                        {
                            Interlocked.Increment(ref _gatewayCallCount);
                            if (OnCreatePaymentLink is not null)
                            {
                                return OnCreatePaymentLink(paymentData, ct);
                            }

                            return Task.FromResult(CreateFakePaymentResult(paymentData));
                        }));
                });
            });

            return customFactory.CreateClient();
        }
    }

    private sealed class FakeTransactionHistoryRepository : ITransactionHistoryRepository
    {
        private readonly ConcurrentDictionary<string, Transactionhistory> _byOrderCode = new(StringComparer.Ordinal);
        private readonly object _updateLock = new();
        private int _addCount;
        private int _markPaidAttemptCount;
        private int _markPaidSuccessCount;

        public int AddTransactionCount => Volatile.Read(ref _addCount);
        public int MarkPaidAttemptCount => Volatile.Read(ref _markPaidAttemptCount);
        public int MarkPaidSuccessCount => Volatile.Read(ref _markPaidSuccessCount);

        public Func<string, DateTime, CancellationToken, Task<int>>? OnTryMarkAsPaid { get; set; }

        public void Seed(Transactionhistory transaction)
        {
            _byOrderCode[transaction.OrderCode] = transaction;
        }

        public void ResetCounters()
        {
            Interlocked.Exchange(ref _addCount, 0);
            Interlocked.Exchange(ref _markPaidAttemptCount, 0);
            Interlocked.Exchange(ref _markPaidSuccessCount, 0);
        }

        public Task AddTransactionAsync(Transactionhistory transaction)
        {
            Interlocked.Increment(ref _addCount);
            _byOrderCode[transaction.OrderCode] = transaction;
            return Task.CompletedTask;
        }

        public Task UpdateTransactionAsync(Transactionhistory transaction)
        {
            _byOrderCode[transaction.OrderCode] = transaction;
            return Task.CompletedTask;
        }

        public Task<Transactionhistory?> GetByOrderCodeAsync(string orderCode)
        {
            _byOrderCode.TryGetValue(orderCode, out var transaction);
            return Task.FromResult(transaction is { DeletedAt: null } ? transaction : null);
        }

        public async Task<int> TryMarkAsPaidAsync(
            string orderCode,
            DateTime paidAtUtc,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _markPaidAttemptCount);

            if (OnTryMarkAsPaid is not null)
            {
                return await OnTryMarkAsPaid(orderCode, paidAtUtc, cancellationToken).ConfigureAwait(false);
            }

            lock (_updateLock)
            {
                if (!_byOrderCode.TryGetValue(orderCode, out var tx) ||
                    tx.DeletedAt is not null ||
                    string.Equals(tx.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                tx.Status = "PAID";
                tx.DateTrade = paidAtUtc;
                tx.UpdatedAt = paidAtUtc;
                Interlocked.Increment(ref _markPaidSuccessCount);
                return 1;
            }
        }

        public Task<IEnumerable<Transactionhistory>> GetSuccessTransactionsAsync()
        {
            var paid = _byOrderCode.Values
                .Where(t => t.DeletedAt is null && string.Equals(t.Status?.Trim(), "PAID", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.DateTrade)
                .AsEnumerable();

            return Task.FromResult(paid);
        }

        public Task<double> GetTotalRevenueAsync(DateTime from, DateTime to) => Task.FromResult(0d);

        public Task<List<ChartDataPoint>> GetRevenueChartAsync(DateTime from, DateTime to)
            => Task.FromResult(new List<ChartDataPoint>());
    }
}
