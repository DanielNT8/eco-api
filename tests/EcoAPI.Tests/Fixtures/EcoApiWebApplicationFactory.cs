using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using CloudinaryDotNet.Actions;
using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.DTO.Community.Response;
using EcoBO.DTO.Contact;
using EcoBO.DTO.Dashboard;
using EcoBO.DTO.Donation;
using EcoBO.DTO.Event;
using EcoBO.DTO.Feedback;
using EcoBO.Enums;
using EcoBO.Exceptions;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Net.payOS.Types;

namespace EcoAPI.Tests.Fixtures;

public class EcoApiWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string TestConnectionString = "Host=localhost;Database=eco_test";
    public const string TestJwtKey = "test-only-jwt-signing-key-minimum-32-bytes!";
    public const string TestJwtIssuer = "test-issuer";
    public const string TestJwtAudience = "test-audience";
    public const string TestPayOSClientId = "test-payos-client-id";
    public const string TestPayOSApiKey = "test-payos-api-key";
    public const string TestPayOSChecksumKey = "test-payos-checksum-key";
    public const string TestPayOSReturnUrl = "https://eco.test/donation/return";
    public const string TestPayOSCancelUrl = "https://eco.test/donation/cancel";

    public static readonly Guid SeededContactId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid SeededFeedbackId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid FullEventId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public StubContactService ContactService { get; } = new();
    public StubFeedbackService FeedbackService { get; } = new();
    public StubCommunityService CommunityService { get; } = new();
    public StubEventService EventService { get; } = new();
    public StubPayOSService PayOSService { get; } = new();
    public StubMediaService MediaService { get; } = new();
    public StubDashboardService DashboardService { get; } = new();

    protected virtual string EnvironmentName => "Development";

    public static Dictionary<string, string?> CreateValidTestConfig() => new()
    {
        ["ConnectionStrings:DefaultConnection"] = TestConnectionString,
        ["JwtOptions:Key"] = TestJwtKey,
        ["JwtOptions:Issuer"] = TestJwtIssuer,
        ["JwtOptions:Audience"] = TestJwtAudience,
        ["JwtOptions:AccessTokenExpirationMinutes"] = "60",
        ["JwtOptions:RefreshTokenExpirationDays"] = "7",
        ["PayOSOptions:ClientId"] = TestPayOSClientId,
        ["PayOSOptions:ApiKey"] = TestPayOSApiKey,
        ["PayOSOptions:ChecksumKey"] = TestPayOSChecksumKey,
        ["PayOSOptions:PartnerCode"] = "",
        ["PayOSOptions:ReturnUrl"] = TestPayOSReturnUrl,
        ["PayOSOptions:CancelUrl"] = TestPayOSCancelUrl,
        ["CloudinaryOptions:CloudName"] = "test-cloud",
        ["CloudinaryOptions:ApiKey"] = "test-cloudinary-api-key",
        ["CloudinaryOptions:ApiSecret"] = "test-cloudinary-api-secret"
    };

    public static void StripSecretsAndInjectTestConfig(
        IConfigurationBuilder configBuilder,
        IReadOnlyDictionary<string, string?>? overrides = null)
    {
        for (var i = configBuilder.Sources.Count - 1; i >= 0; i--)
        {
            if (configBuilder.Sources[i] is JsonConfigurationSource jsonSource &&
                jsonSource.Path is not null &&
                jsonSource.Path.EndsWith("secrets.json", StringComparison.OrdinalIgnoreCase))
            {
                configBuilder.Sources.RemoveAt(i);
            }
        }

        var merged = CreateValidTestConfig();
        if (overrides is not null)
        {
            foreach (var kvp in overrides)
            {
                merged[kvp.Key] = kvp.Value;
            }
        }

        configBuilder.AddInMemoryCollection(merged);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            StripSecretsAndInjectTestConfig(configBuilder);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IContactService>();
            services.RemoveAll<IFeedbackService>();
            services.RemoveAll<ICommunityService>();
            services.RemoveAll<IEventService>();
            services.RemoveAll<IPayOSService>();
            services.RemoveAll<IMediaService>();
            services.RemoveAll<IDashboardService>();

            services.AddSingleton<IContactService>(ContactService);
            services.AddSingleton<IFeedbackService>(FeedbackService);
            services.AddSingleton<ICommunityService>(CommunityService);
            services.AddSingleton<IEventService>(EventService);
            services.AddSingleton<IPayOSService>(PayOSService);
            services.AddSingleton<IMediaService>(MediaService);
            services.AddSingleton<IDashboardService>(DashboardService);
        });
    }

    public static string MintJwtToken(string role, Guid? userId = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, (userId ?? Guid.NewGuid()).ToString()),
            new Claim(ClaimTypes.Role, role)
        };

        var token = new JwtSecurityToken(
            issuer: TestJwtIssuer,
            audience: TestJwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public sealed class StubContactService : IContactService
    {
        private readonly ConcurrentDictionary<Guid, ContactResponse> _store = new();

        public StubContactService()
        {
            _store[SeededContactId] = new ContactResponse
            {
                ContactId = SeededContactId,
                UserName = "Seeded Contact",
                ContactInfo = "seeded@eco.test",
                Message = "Initial contact",
                Status = ContactStatus.PENDING.ToString(),
                CreatedAt = DateTime.UtcNow
            };
        }

        public Task<ContactResponse> CreateAsync(ContactRequest request)
        {
            var response = new ContactResponse
            {
                ContactId = Guid.NewGuid(),
                UserName = request.UserName,
                ContactInfo = request.ContactInfo,
                Message = request.Message,
                Status = ContactStatus.PENDING.ToString(),
                CreatedAt = DateTime.UtcNow
            };
            _store[response.ContactId] = response;
            return Task.FromResult(response);
        }

        public Task<PagedResult<ContactResponse>> GetAllAsync(ContactFilterParam filter)
        {
            var items = _store.Values.ToList();
            return Task.FromResult(new PagedResult<ContactResponse>(
                items,
                items.Count,
                filter.PageNumber,
                filter.PageSize));
        }

        public Task<ContactResponse?> GetByIdAsync(Guid id)
        {
            _store.TryGetValue(id, out var contact);
            return Task.FromResult(contact);
        }

        public Task<ContactResponse?> UpdateStatusAsync(Guid contactId, ContactStatus newStatus)
        {
            if (!_store.TryGetValue(contactId, out var contact))
            {
                return Task.FromResult<ContactResponse?>(null);
            }

            var updated = new ContactResponse
            {
                ContactId = contact.ContactId,
                UserName = contact.UserName,
                ContactInfo = contact.ContactInfo,
                Message = contact.Message,
                Status = newStatus.ToString(),
                CreatedAt = contact.CreatedAt
            };
            _store[contactId] = updated;
            return Task.FromResult<ContactResponse?>(updated);
        }

        public Task<bool> DeleteAsync(Guid contactId)
        {
            return Task.FromResult(_store.TryRemove(contactId, out _));
        }
    }

    public sealed class StubFeedbackService : IFeedbackService
    {
        private readonly ConcurrentDictionary<Guid, FeedbackResponse> _store = new();

        public StubFeedbackService()
        {
            _store[SeededFeedbackId] = new FeedbackResponse
            {
                Id = SeededFeedbackId,
                UserName = "Seeded Feedback",
                Message = "Initial feedback",
                ContactInfo = "feedback@eco.test",
                CreatedAt = DateTime.UtcNow
            };
        }

        public Task<PagedResult<FeedbackResponse>> GetAllAsync(FeedbackFilterParam filter)
        {
            var items = _store.Values.ToList();
            return Task.FromResult(new PagedResult<FeedbackResponse>(
                items,
                items.Count,
                filter.PageIndex,
                filter.PageSize));
        }

        public Task<FeedbackResponse?> GetByIdAsync(Guid id)
        {
            _store.TryGetValue(id, out var feedback);
            return Task.FromResult(feedback);
        }

        public Task AddAsync(FeedbackRequest request)
        {
            var id = Guid.NewGuid();
            _store[id] = new FeedbackResponse
            {
                Id = id,
                UserName = request.UserName,
                Message = request.Message,
                ContactInfo = request.ContactInfo,
                CreatedAt = DateTime.UtcNow
            };
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Guid id, FeedbackRequest request)
        {
            if (!_store.ContainsKey(id))
            {
                throw new NotFoundException(ErrorCodes.FEEDBACK_NOT_FOUND, "Feedback not found.");
            }

            _store[id] = new FeedbackResponse
            {
                Id = id,
                UserName = request.UserName,
                Message = request.Message,
                ContactInfo = request.ContactInfo,
                CreatedAt = DateTime.UtcNow
            };
            return Task.CompletedTask;
        }

        public Task DeleteAsync(Guid id)
        {
            if (!_store.TryRemove(id, out _))
            {
                throw new NotFoundException(ErrorCodes.FEEDBACK_NOT_FOUND, "Feedback not found.");
            }

            return Task.CompletedTask;
        }
    }

    public sealed class StubCommunityService : ICommunityService
    {
        public Func<Task<PagedResult<PostDto>>>? OnGetPosts { get; set; }
        public Func<Guid, Guid, bool, Task>? OnDeletePost { get; set; }

        public Task<PagedResult<PostDto>> GetPostsAsync(PostFilterRequest filter, Guid? currentUserId)
        {
            if (OnGetPosts is not null)
            {
                return OnGetPosts();
            }

            return Task.FromResult(new PagedResult<PostDto>(new List<PostDto>(), 0, filter.PageIndex, filter.PageSize));
        }

        public Task CreatePostAsync(Guid userId, CreatePostRequest request) => Task.CompletedTask;

        public Task ToggleLikeAsync(Guid userId, Guid postId) => Task.CompletedTask;

        public Task<PostDto> GetPostDetailBySlugAsync(string slug, Guid? currentUserId)
            => throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

        public Task<List<HashtagDto>> SearchHashtagsAsync(string keyword)
            => Task.FromResult(new List<HashtagDto>());

        public Task<List<HashtagDto>> GetTrendingHashtagsAsync()
            => Task.FromResult(new List<HashtagDto>());

        public Task<PagedResult<CommentDto>> GetCommentsAsync(Guid postId, int page, int size)
            => Task.FromResult(new PagedResult<CommentDto>(new List<CommentDto>(), 0, page, size));

        public Task CreateCommentAsync(Guid userId, CreateCommentRequest request) => Task.CompletedTask;

        public Task DeletePostAsync(Guid postId, Guid currentUserId, bool isAdmin)
        {
            if (OnDeletePost is not null)
            {
                return OnDeletePost(postId, currentUserId, isAdmin);
            }

            return Task.CompletedTask;
        }
    }

    public sealed class StubEventService : IEventService
    {
        public Task<PagedResult<EventDto>> GetEventsAsync(string keyword, int page, int size, Guid? currentUserId)
            => Task.FromResult(new PagedResult<EventDto>(new List<EventDto>(), 0, page, size));

        public Task<EventDto> GetEventDetailAsync(string slug, Guid? currentUserId)
            => throw new NotFoundException(ErrorCodes.EVENT_NOT_FOUND, "Event not found.");

        public Task CreateEventAsync(Guid adminId, CreateEventRequest request) => Task.CompletedTask;

        public Task JoinEventAsync(Guid eventId, Guid? userId, JoinEventRequest request)
        {
            if (eventId == FullEventId)
            {
                throw new ConflictException(ErrorCodes.EVENT_FULL, "Event has reached maximum participant capacity.");
            }

            return Task.CompletedTask;
        }
    }

    public sealed class StubPayOSService : IPayOSService
    {
        public Func<DonationRequest, string, CancellationToken, Task<DonationResponse>>? OnCreateDonationPayment { get; set; }
        public Func<WebhookType?, CancellationToken, Task>? OnVerifyAndProcessWebhook { get; set; }

        public Task<DonationResponse> CreateDonationPaymentAsync(
            DonationRequest request,
            string idempotencyKey,
            CancellationToken cancellationToken = default)
        {
            if (OnCreateDonationPayment is not null)
            {
                return OnCreateDonationPayment(request, idempotencyKey, cancellationToken);
            }

            throw new ExternalServiceException(
                ErrorCodes.PAYMENT_CREATION_FAILED,
                "Failed to create payment link with payment provider.");
        }

        public Task<PaymentLinkInformation> GetPaymentInfoAsync(long paymentLinkId)
            => throw new NotFoundException(ErrorCodes.RESOURCE_NOT_FOUND, "Payment link not found.");

        public Task<IEnumerable<DonationHistoryDto>> GetPublicDonationHistoryAsync()
            => Task.FromResult<IEnumerable<DonationHistoryDto>>(Array.Empty<DonationHistoryDto>());

        public Task VerifyAndProcessWebhook(WebhookType? webhookBody, CancellationToken cancellationToken = default)
        {
            if (OnVerifyAndProcessWebhook is not null)
            {
                return OnVerifyAndProcessWebhook(webhookBody, cancellationToken);
            }

            return Task.CompletedTask;
        }
    }

    public sealed class StubMediaService : IMediaService
    {
        public Task<ImageUploadResult> UploadImageAsync(IFormFile file)
            => Task.FromResult(new ImageUploadResult());

        public Task<VideoUploadResult> UploadVideoAsync(IFormFile file)
            => Task.FromResult(new VideoUploadResult());

        public Task<DeletionResult> DeleteMediaAsync(string publicId)
            => Task.FromResult(new DeletionResult());
    }

    public sealed class StubDashboardService : IDashboardService
    {
        public Task<DashboardResponse> GetDashboardStatsAsync(DashboardFilterRequest request)
            => Task.FromResult(new DashboardResponse
            {
                TotalRevenue = new MetricItem { Value = 0, PreviousValue = 0 },
                NewUsers = new MetricItem { Value = 0, PreviousValue = 0 },
                ProcessedContacts = new MetricItem { Value = 0, PreviousValue = 0 },
                RevenueChart = new List<ChartDataPoint>()
            });
    }
}
