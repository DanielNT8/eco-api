using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EcoAPI.Tests.Fixtures;
using EcoBO.Common;
using EcoBO.Exceptions;
using Microsoft.IdentityModel.Tokens;

namespace EcoAPI.Tests;

public sealed class CommunityEndpointTests : IClassFixture<EcoApiWebApplicationFactory>
{
    private readonly EcoApiWebApplicationFactory _factory;

    public CommunityEndpointTests(EcoApiWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DeletePost_WhenUnauthenticated_Returns401ProblemDetails()
    {
        using var client = _factory.CreateClient();

        using var response = await client.DeleteAsync($"/api/community/posts/{Guid.NewGuid()}");

        await AssertProblemDetailsAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.AUTH_UNAUTHORIZED);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    public async Task DeletePost_WhenMissingOrInvalidNameIdentifierClaim_Returns401ProblemDetails(string? claimValue)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", MintTokenWithCustomNameIdentifier("User", claimValue));

        using var response = await client.DeleteAsync($"/api/community/posts/{Guid.NewGuid()}");

        await AssertProblemDetailsAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.AUTH_UNAUTHORIZED);
    }

    [Fact]
    public async Task DeletePost_WhenNonAuthorUser_Returns403ProblemDetails()
    {
        _factory.CommunityService.OnDeletePost = (_, _, _) =>
            throw new ForbiddenException(ErrorCodes.AUTH_FORBIDDEN, "You do not have permission to delete this post.");

        try
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("User", Guid.NewGuid()));

            using var response = await client.DeleteAsync($"/api/community/posts/{Guid.NewGuid()}");

            await AssertProblemDetailsAsync(response, HttpStatusCode.Forbidden, ErrorCodes.AUTH_FORBIDDEN);
        }
        finally
        {
            _factory.CommunityService.OnDeletePost = null;
        }
    }

    [Fact]
    public async Task DeletePost_WhenMissingPost_Returns404ProblemDetails()
    {
        _factory.CommunityService.OnDeletePost = (_, _, _) =>
            throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

        try
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("User", Guid.NewGuid()));

            using var response = await client.DeleteAsync($"/api/community/posts/{Guid.NewGuid()}");

            await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound, ErrorCodes.POST_NOT_FOUND);
        }
        finally
        {
            _factory.CommunityService.OnDeletePost = null;
        }
    }

    [Fact]
    public async Task DeletePost_WhenAuthor_Returns204AndPassesIsAdminFalse()
    {
        var postId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        Guid? capturedPostId = null;
        Guid? capturedUserId = null;
        bool? capturedIsAdmin = null;

        _factory.CommunityService.OnDeletePost = (pid, uid, isAdmin) =>
        {
            capturedPostId = pid;
            capturedUserId = uid;
            capturedIsAdmin = isAdmin;
            return Task.CompletedTask;
        };

        try
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("User", userId));

            using var response = await client.DeleteAsync($"/api/community/posts/{postId}");

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(postId, capturedPostId);
            Assert.Equal(userId, capturedUserId);
            Assert.False(capturedIsAdmin);
        }
        finally
        {
            _factory.CommunityService.OnDeletePost = null;
        }
    }

    [Fact]
    public async Task DeletePost_WhenAdmin_Returns204AndPassesIsAdminTrue()
    {
        var postId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        Guid? capturedPostId = null;
        Guid? capturedUserId = null;
        bool? capturedIsAdmin = null;

        _factory.CommunityService.OnDeletePost = (pid, uid, isAdmin) =>
        {
            capturedPostId = pid;
            capturedUserId = uid;
            capturedIsAdmin = isAdmin;
            return Task.CompletedTask;
        };

        try
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", EcoApiWebApplicationFactory.MintJwtToken("Admin", adminId));

            using var response = await client.DeleteAsync($"/api/community/posts/{postId}");

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(postId, capturedPostId);
            Assert.Equal(adminId, capturedUserId);
            Assert.True(capturedIsAdmin);
        }
        finally
        {
            _factory.CommunityService.OnDeletePost = null;
        }
    }

    [Fact]
    public async Task OpenApiDocument_DocumentsDeleteCommunityPostEndpoint()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);

        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/community/posts/{id}", out var postIdPath));
        Assert.True(postIdPath.TryGetProperty("delete", out var deleteOp));
        var responses = deleteOp.GetProperty("responses");
        Assert.True(responses.TryGetProperty("204", out _));
        Assert.True(responses.TryGetProperty("401", out _));
        Assert.True(responses.TryGetProperty("403", out _));
        Assert.True(responses.TryGetProperty("404", out _));
    }

    private static string MintTokenWithCustomNameIdentifier(string role, string? nameIdentifier)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(EcoApiWebApplicationFactory.TestJwtKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (nameIdentifier is not null)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, nameIdentifier));
        }

        var token = new JwtSecurityToken(
            issuer: EcoApiWebApplicationFactory.TestJwtIssuer,
            audience: EcoApiWebApplicationFactory.TestJwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task AssertProblemDetailsAsync(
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
    }
}
