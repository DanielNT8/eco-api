using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EcoAPI.Tests.Fixtures;
using EcoBO.Common;
using EcoBO.DTO.Contact;
using EcoBO.DTO.Event;
using EcoBO.DTO.Feedback;
using EcoService.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EcoAPI.Tests;

public sealed class ProblemDetailsAndValidationTests : IClassFixture<EcoApiWebApplicationFactory>
{
    private readonly EcoApiWebApplicationFactory _factory;

    public ProblemDetailsAndValidationTests(EcoApiWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostContact_WithEmptyUserName_Returns400ValidationProblemDetails()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/contacts", new ContactRequest
        {
            UserName = "",
            ContactInfo = "visitor@eco.test",
            Message = "Hello"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal(ErrorCodes.VALIDATION_FAILED, root.GetProperty("errorCode").GetString());
        Assert.True(root.TryGetProperty("errors", out var errors));
        Assert.True(errors.TryGetProperty("UserName", out _));
    }

    [Fact]
    public async Task PostFeedback_WithInvalidFields_Returns400ValidationProblemDetails()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/feedbacks", new FeedbackRequest
        {
            UserName = "",
            Message = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal(ErrorCodes.VALIDATION_FAILED, root.GetProperty("errorCode").GetString());
        var errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty("UserName", out _));
        Assert.True(errors.TryGetProperty("Message", out _));
    }

    [Fact]
    public async Task JoinEvent_WithInvalidEmail_Returns400ValidationProblemDetails()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/api/events/{Guid.NewGuid()}/join", new JoinEventRequest
        {
            ParticipantName = "",
            ParticipantEmail = "invalid-email"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal(ErrorCodes.VALIDATION_FAILED, root.GetProperty("errorCode").GetString());
        var errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty("ParticipantName", out _));
        Assert.True(errors.TryGetProperty("ParticipantEmail", out _));
    }

    [Fact]
    public async Task GetMissingContact_AsAdmin_Returns404ContactNotFound()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("Admin"));

        using var response = await client.GetAsync($"/api/contacts/{Guid.NewGuid()}");

        await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound, ErrorCodes.CONTACT_NOT_FOUND);
    }

    [Fact]
    public async Task GetMissingFeedback_AsAdmin_Returns404FeedbackNotFound()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("Admin"));

        using var response = await client.GetAsync($"/api/feedbacks/{Guid.NewGuid()}");

        await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound, ErrorCodes.FEEDBACK_NOT_FOUND);
    }

    [Fact]
    public async Task GetMissingPostBySlug_Returns404PostNotFound()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/community/posts/non-existent-slug");

        await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound, ErrorCodes.POST_NOT_FOUND);
    }

    [Fact]
    public async Task JoinFullEvent_Returns409EventFull()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            $"/api/events/{EcoApiWebApplicationFactory.FullEventId}/join",
            new JoinEventRequest
            {
                ParticipantName = "Eco Participant",
                ParticipantEmail = "participant@eco.test"
            });

        await AssertProblemDetailsAsync(response, HttpStatusCode.Conflict, ErrorCodes.EVENT_FULL);
    }

    [Fact]
    public async Task UnhandledException_Returns500WithoutLeakingExceptionMessage()
    {
        using var factoryWithFault = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICommunityService>();
                services.AddSingleton<ICommunityService>(new EcoApiWebApplicationFactory.StubCommunityService
                {
                    OnGetPosts = () => throw new InvalidOperationException("secret database details")
                });
            });
        });

        using var client = factoryWithFault.CreateClient();
        using var response = await client.GetAsync("/api/community/posts");

        var body = await AssertProblemDetailsAsync(
            response,
            HttpStatusCode.InternalServerError,
            ErrorCodes.INTERNAL_SERVER_ERROR);

        Assert.DoesNotContain("secret database details", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetOpenApiDocument_InDevelopment_Returns200ValidJson()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("openapi", out var version));
        Assert.False(string.IsNullOrWhiteSpace(version.GetString()));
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
}
