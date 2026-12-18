using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EcoAPI.Tests.Fixtures;
using EcoBO.Common;
using EcoBO.DTO.Contact;
using EcoBO.DTO.Feedback;

namespace EcoAPI.Tests;

public sealed class AuthzEndpointTests : IClassFixture<EcoApiWebApplicationFactory>
{
    private readonly EcoApiWebApplicationFactory _factory;

    public AuthzEndpointTests(EcoApiWebApplicationFactory factory)
    {
        _factory = factory;
    }

    public static TheoryData<string, string> ProtectedEndpoints => new()
    {
        { "GET", "/api/contacts" },
        { "GET", $"/api/contacts/{EcoApiWebApplicationFactory.SeededContactId}" },
        { "PUT", $"/api/contacts/{EcoApiWebApplicationFactory.SeededContactId}/status?status=DONE" },
        { "DELETE", $"/api/contacts/{EcoApiWebApplicationFactory.SeededContactId}" },
        { "GET", "/api/feedbacks" },
        { "GET", $"/api/feedbacks/{EcoApiWebApplicationFactory.SeededFeedbackId}" },
        { "PUT", $"/api/feedbacks/{EcoApiWebApplicationFactory.SeededFeedbackId}" },
        { "DELETE", $"/api/feedbacks/{EcoApiWebApplicationFactory.SeededFeedbackId}" }
    };

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public async Task ProtectedEndpoints_WhenUnauthenticated_Return401ProblemDetails(string method, string path)
    {
        using var client = _factory.CreateClient();
        using var request = CreateRequest(method, path);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertProblemDetailsAsync(response, 401, ErrorCodes.AUTH_UNAUTHORIZED);
    }

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public async Task ProtectedEndpoints_WhenUserRole_Return403ProblemDetails(string method, string path)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("User"));

        using var request = CreateRequest(method, path);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertProblemDetailsAsync(response, 403, ErrorCodes.AUTH_FORBIDDEN);
    }

    [Fact]
    public async Task ContactEndpoints_WhenAdminRole_Return200And204()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("Admin"));

        var created = await _factory.ContactService.CreateAsync(new ContactRequest
        {
            UserName = "Admin Check",
            ContactInfo = "admin-check@eco.test",
            Message = "Check"
        });

        using var getAllResponse = await client.GetAsync("/api/contacts");
        Assert.Equal(HttpStatusCode.OK, getAllResponse.StatusCode);

        using var getByIdResponse = await client.GetAsync($"/api/contacts/{created.ContactId}");
        Assert.Equal(HttpStatusCode.OK, getByIdResponse.StatusCode);

        using var updateStatusResponse = await client.PutAsync(
            $"/api/contacts/{created.ContactId}/status?status=DONE",
            content: null);
        Assert.Equal(HttpStatusCode.OK, updateStatusResponse.StatusCode);

        using var deleteResponse = await client.DeleteAsync($"/api/contacts/{created.ContactId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task FeedbackEndpoints_WhenAdminRole_Return200()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("Admin"));

        await _factory.FeedbackService.AddAsync(new FeedbackRequest
        {
            UserName = "Admin Feedback Target",
            Message = "Initial message",
            ContactInfo = "target@eco.test"
        });

        var list = await _factory.FeedbackService.GetAllAsync(new FeedbackFilterParam());
        var targetId = list.Items.First(x => x.UserName == "Admin Feedback Target").Id;

        using var getAllResponse = await client.GetAsync("/api/feedbacks");
        Assert.Equal(HttpStatusCode.OK, getAllResponse.StatusCode);

        using var getByIdResponse = await client.GetAsync($"/api/feedbacks/{targetId}");
        Assert.Equal(HttpStatusCode.OK, getByIdResponse.StatusCode);

        using var updateResponse = await client.PutAsJsonAsync($"/api/feedbacks/{targetId}", new FeedbackRequest
        {
            UserName = "Updated Feedback User",
            Message = "Updated feedback message",
            ContactInfo = "updated@eco.test"
        });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        using var deleteResponse = await client.DeleteAsync($"/api/feedbacks/{targetId}");
        Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task PublicCreateEndpoints_WhenUnauthenticated_Return200()
    {
        using var client = _factory.CreateClient();

        using var contactResponse = await client.PostAsJsonAsync("/api/contacts", new ContactRequest
        {
            UserName = "Public Visitor",
            ContactInfo = "visitor@eco.test",
            Message = "Hello Eco!"
        });
        Assert.Equal(HttpStatusCode.OK, contactResponse.StatusCode);

        using var feedbackResponse = await client.PostAsJsonAsync("/api/feedbacks", new FeedbackRequest
        {
            UserName = "Public Feedback",
            Message = "Great initiative!",
            ContactInfo = "feedback-visitor@eco.test"
        });
        Assert.Equal(HttpStatusCode.OK, feedbackResponse.StatusCode);
    }

    private static HttpRequestMessage CreateRequest(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);

        if (method == "PUT" && path.StartsWith("/api/feedbacks/", StringComparison.OrdinalIgnoreCase))
        {
            request.Content = JsonContent.Create(new FeedbackRequest
            {
                UserName = "Test User",
                Message = "Test feedback message"
            });
        }

        return request;
    }

    private static async Task AssertProblemDetailsAsync(
        HttpResponseMessage response,
        int expectedStatus,
        string expectedErrorCode)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal(expectedStatus, root.GetProperty("status").GetInt32());
        Assert.Equal(expectedErrorCode, root.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
    }
}
