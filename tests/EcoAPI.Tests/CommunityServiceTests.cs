using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoRepository.Interfaces;
using EcoService.Services;
using EcoService.Validators;

namespace EcoAPI.Tests;

public sealed class CommunityServiceTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public async Task GetPostsAsync_UsesO1BatchQueries_RegardlessOfPageSize(int pageSize, bool authenticated)
    {
        var currentUserId = authenticated ? Guid.NewGuid() : (Guid?)null;
        var repo = new FakeCommunityRepository();
        var likedPostId = repo.SeedPosts(pageSize, includeAuthor: true).First();
        if (currentUserId.HasValue)
        {
            repo.SeedLikes(currentUserId.Value, likedPostId);
        }

        var service = new CommunityService(repo);
        var result = await service.GetPostsAsync(new PostFilterRequest { PageIndex = 1, PageSize = pageSize }, currentUserId);

        Assert.Equal(pageSize, result.Items.Count);
        Assert.Equal(1, repo.GetHashtagsByPostIdsCalls);
        Assert.Equal(authenticated ? 1 : 0, repo.GetLikedPostIdsCalls);
        Assert.Equal(0, repo.GetHashtagsByPostIdCalls);
        Assert.Equal(0, repo.GetInteractionCalls);

        Assert.All(result.Items, item => Assert.Equal(2, item.Hashtags.Count));
        Assert.Equal(authenticated, result.Items.First(i => i.Id == likedPostId).IsLikedByCurrentUser);
        if (pageSize > 1)
        {
            Assert.All(result.Items.Where(i => i.Id != likedPostId), i => Assert.False(i.IsLikedByCurrentUser));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetPostsAsync_WhenPageIsEmpty_SkipsBatchQueries(bool authenticated)
    {
        var currentUserId = authenticated ? Guid.NewGuid() : (Guid?)null;
        var repo = new FakeCommunityRepository();
        var service = new CommunityService(repo);

        var result = await service.GetPostsAsync(new PostFilterRequest { PageIndex = 1, PageSize = 10 }, currentUserId);

        Assert.Empty(result.Items);
        Assert.Equal(0, repo.GetHashtagsByPostIdsCalls);
        Assert.Equal(0, repo.GetLikedPostIdsCalls);
        Assert.Equal(0, repo.GetHashtagsByPostIdCalls);
        Assert.Equal(0, repo.GetInteractionCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetPostDetailBySlugAsync_ReusesIncludedTags_AndIncrementsViewCountAtomically(bool authenticated)
    {
        var currentUserId = authenticated ? Guid.NewGuid() : (Guid?)null;
        var repo = new FakeCommunityRepository();
        var postId = repo.SeedSinglePost("eco-slug", viewCount: 7, tagNames: ["eco", "green"]);
        if (currentUserId.HasValue)
        {
            repo.SeedLikes(currentUserId.Value, postId);
        }

        var service = new CommunityService(repo);
        var dto = await service.GetPostDetailBySlugAsync("eco-slug", currentUserId);

        Assert.Equal(8, dto.ViewCount);
        Assert.Equal(new[] { "eco", "green" }, dto.Hashtags);
        Assert.Equal(authenticated, dto.IsLikedByCurrentUser);
        Assert.Equal(1, repo.IncrementPostViewCountCalls);
        Assert.Equal(0, repo.UpdatePostCalls);
        Assert.Equal(0, repo.GetHashtagsByPostIdCalls);
        Assert.Equal(0, repo.GetInteractionCalls);
        Assert.Equal(authenticated ? 1 : 0, repo.GetLikedPostIdsCalls);
    }

    [Fact]
    public async Task GetPostDetailBySlugAsync_WhenMissing_ThrowsPostNotFound()
    {
        var repo = new FakeCommunityRepository();
        var service = new CommunityService(repo);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => service.GetPostDetailBySlugAsync("missing", null));

        Assert.Equal(ErrorCodes.POST_NOT_FOUND, ex.ErrorCode);
        Assert.Equal(0, repo.IncrementPostViewCountCalls);
    }

    [Fact]
    public async Task CreatePostAsync_NormalizesDeduplicatesAndSortsHashtags()
    {
        var repo = new FakeCommunityRepository();
        var service = new CommunityService(repo);
        var userId = Guid.NewGuid();

        await service.CreatePostAsync(userId, new CreatePostRequest
        {
            Title = "Zero Waste Guide",
            Content = "Practical zero waste tips.",
            Hashtags = ["  #Zebra ", "eco", "  ", "#", "ECO", "#Alpha", "##beta", null!]
        });

        Assert.Equal(1, repo.CreatePostWithHashtagsCalls);
        Assert.NotNull(repo.LastCreatedPost);
        Assert.Equal(userId, repo.LastCreatedPost!.UserId);
        Assert.Equal(new[] { "alpha", "beta", "eco", "zebra" }, repo.LastNormalizedTags);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    [InlineData("  #Eco ", "eco")]
    [InlineData("##Green", "green")]
    public async Task SearchHashtagsAsync_HandlesNullAndWhitespaceSafely(string? rawKeyword, string expectedKeyword)
    {
        var repo = new FakeCommunityRepository();
        var service = new CommunityService(repo);

        var results = await service.SearchHashtagsAsync(rawKeyword!);

        Assert.NotNull(results);
        Assert.Equal(expectedKeyword, repo.LastSearchKeyword);
    }

    [Fact]
    public async Task DeletePostAsync_WhenPostMissing_ThrowsNotFound()
    {
        var repo = new FakeCommunityRepository();
        var service = new CommunityService(repo);

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            () => service.DeletePostAsync(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));

        Assert.Equal(ErrorCodes.POST_NOT_FOUND, ex.ErrorCode);
        Assert.Equal(0, repo.SoftDeleteCalls);
    }

    [Fact]
    public async Task DeletePostAsync_WhenNonAuthorNonAdmin_ThrowsForbidden()
    {
        var repo = new FakeCommunityRepository();
        var authorId = Guid.NewGuid();
        var postId = repo.SeedSinglePost("authored-post", authorId: authorId);
        var service = new CommunityService(repo);

        var ex = await Assert.ThrowsAsync<ForbiddenException>(
            () => service.DeletePostAsync(postId, Guid.NewGuid(), isAdmin: false));

        Assert.Equal(ErrorCodes.AUTH_FORBIDDEN, ex.ErrorCode);
        Assert.Equal(0, repo.SoftDeleteCalls);
    }

    [Fact]
    public async Task DeletePostAsync_WhenAuthor_Succeeds()
    {
        var repo = new FakeCommunityRepository();
        var authorId = Guid.NewGuid();
        var postId = repo.SeedSinglePost("author-deletes", authorId: authorId);
        var service = new CommunityService(repo);

        await service.DeletePostAsync(postId, authorId, isAdmin: false);

        Assert.Equal(1, repo.SoftDeleteCalls);
        Assert.Equal(postId, repo.LastSoftDeletedPostId);
    }

    [Fact]
    public async Task DeletePostAsync_WhenAdminNonAuthor_Succeeds()
    {
        var repo = new FakeCommunityRepository();
        var authorId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var postId = repo.SeedSinglePost("admin-deletes", authorId: authorId);
        var service = new CommunityService(repo);

        await service.DeletePostAsync(postId, adminId, isAdmin: true);

        Assert.Equal(1, repo.SoftDeleteCalls);
        Assert.Equal(postId, repo.LastSoftDeletedPostId);
    }

    [Fact]
    public async Task DeletePostAsync_WhenConcurrentLoser_ThrowsNotFound()
    {
        var repo = new FakeCommunityRepository { SoftDeleteReturnValue = false };
        var authorId = Guid.NewGuid();
        var postId = repo.SeedSinglePost("race-post", authorId: authorId);
        var service = new CommunityService(repo);

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            () => service.DeletePostAsync(postId, authorId, isAdmin: false));

        Assert.Equal(ErrorCodes.POST_NOT_FOUND, ex.ErrorCode);
        Assert.Equal(1, repo.SoftDeleteCalls);
    }

    [Fact]
    public void CreatePostRequestValidator_AcceptsValidTags_Including50CharAfterHash()
    {
        var validator = new CreatePostRequestValidator();
        var request = new CreatePostRequest
        {
            Title = "Valid Post Title",
            Content = "Valid post content.",
            Hashtags = ["#eco", "#" + new string('a', 50)]
        };

        var result = validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreatePostRequestValidator_RejectsTagExceeding50CharsAfterHash()
    {
        var validator = new CreatePostRequestValidator();
        var request = new CreatePostRequest
        {
            Title = "Valid Post Title",
            Content = "Valid post content.",
            Hashtags = ["#" + new string('a', 51)]
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Each hashtag cannot exceed 50 characters.");
    }

    private sealed class FakeCommunityRepository : ICommunityRepository
    {
        private readonly List<CommunityPost> _posts = new();
        private readonly Dictionary<Guid, List<string>> _tagsByPost = new();
        private readonly Dictionary<Guid, HashSet<Guid>> _likesByUser = new();

        public int GetHashtagsByPostIdsCalls { get; private set; }
        public int GetLikedPostIdsCalls { get; private set; }
        public int GetHashtagsByPostIdCalls { get; private set; }
        public int GetInteractionCalls { get; private set; }
        public int IncrementPostViewCountCalls { get; private set; }
        public int UpdatePostCalls { get; private set; }
        public int CreatePostWithHashtagsCalls { get; private set; }
        public int SoftDeleteCalls { get; private set; }

        public bool SoftDeleteReturnValue { get; set; } = true;
        public CommunityPost? LastCreatedPost { get; private set; }
        public IReadOnlyList<string> LastNormalizedTags { get; private set; } = Array.Empty<string>();
        public string? LastSearchKeyword { get; private set; }
        public Guid? LastSoftDeletedPostId { get; private set; }

        public List<Guid> SeedPosts(int count, bool includeAuthor = false)
        {
            var ids = new List<Guid>(count);
            for (var i = 0; i < count; i++)
            {
                var id = Guid.NewGuid();
                var authorId = Guid.NewGuid();
                _posts.Add(new CommunityPost
                {
                    Id = id,
                    UserId = authorId,
                    Title = $"Post {i}",
                    Slug = $"post-{i}",
                    Content = $"Content {i}",
                    Status = "PUBLISHED",
                    CreatedAt = DateTime.UtcNow.AddMinutes(-i),
                    User = includeAuthor ? new User { Id = authorId, Username = $"user{i}" } : null
                });
                _tagsByPost[id] = new List<string> { "eco", $"tag{i}" };
                ids.Add(id);
            }

            return ids;
        }

        public Guid SeedSinglePost(string slug, int viewCount = 0, Guid? authorId = null, string[]? tagNames = null)
        {
            var id = Guid.NewGuid();
            var ownerId = authorId ?? Guid.NewGuid();
            var tags = tagNames ?? new[] { "eco" };

            var post = new CommunityPost
            {
                Id = id,
                UserId = ownerId,
                Title = "Single Post",
                Slug = slug,
                Content = "Body",
                ViewCount = viewCount,
                Status = "PUBLISHED",
                CreatedAt = DateTime.UtcNow,
                User = new User { Id = ownerId, Username = "author" },
                CommunityPostTags = tags.Select(t => new CommunityPostTag
                {
                    PostId = id,
                    HashtagId = Guid.NewGuid(),
                    Hashtag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = t, UsageCount = 1 }
                }).ToList()
            };

            _posts.Add(post);
            _tagsByPost[id] = tags.ToList();
            return id;
        }

        public void SeedLikes(Guid userId, params Guid[] postIds)
        {
            if (!_likesByUser.TryGetValue(userId, out var set))
            {
                set = new HashSet<Guid>();
                _likesByUser[userId] = set;
            }

            foreach (var postId in postIds)
            {
                set.Add(postId);
            }
        }

        public Task<PagedResult<CommunityPost>> GetPostsAsync(PostFilterRequest filter)
        {
            var active = _posts.Where(p => p.DeletedAt == null).ToList();
            var pageItems = active
                .Skip((filter.PageIndex - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ToList();

            return Task.FromResult(new PagedResult<CommunityPost>(pageItems, active.Count, filter.PageIndex, filter.PageSize));
        }

        public Task<CommunityPost?> GetPostByIdAsync(Guid id)
            => Task.FromResult(_posts.FirstOrDefault(p => p.Id == id && p.DeletedAt == null));

        public Task AddPostAsync(CommunityPost post)
        {
            _posts.Add(post);
            return Task.CompletedTask;
        }

        public Task UpdatePostAsync(CommunityPost post)
        {
            UpdatePostCalls++;
            return Task.CompletedTask;
        }

        public Task<CommunityPost?> GetPostBySlugAsync(string slug)
            => Task.FromResult(_posts.FirstOrDefault(p => p.Slug == slug && p.DeletedAt == null));

        public Task IncrementPostViewCountAsync(Guid postId, CancellationToken cancellationToken = default)
        {
            IncrementPostViewCountCalls++;
            return Task.CompletedTask;
        }

        public Task<Guid?> GetPostAuthorIdAsync(Guid postId, CancellationToken cancellationToken = default)
        {
            var post = _posts.FirstOrDefault(p => p.Id == postId && p.DeletedAt == null);
            return Task.FromResult(post?.UserId);
        }

        public Task CreatePostWithHashtagsAsync(
            CommunityPost post,
            IReadOnlyList<string> normalizedTagNames,
            CancellationToken cancellationToken = default)
        {
            CreatePostWithHashtagsCalls++;
            LastCreatedPost = post;
            LastNormalizedTags = normalizedTagNames.ToList();
            _posts.Add(post);
            return Task.CompletedTask;
        }

        public Task<bool> SoftDeletePostWithHashtagDecrementAsync(
            Guid postId,
            DateTime deletedAtUtc,
            CancellationToken cancellationToken = default)
        {
            SoftDeleteCalls++;
            LastSoftDeletedPostId = postId;
            return Task.FromResult(SoftDeleteReturnValue);
        }

        public Task<CommunityInteraction?> GetInteractionAsync(Guid userId, Guid targetId, string type)
        {
            GetInteractionCalls++;
            return Task.FromResult<CommunityInteraction?>(null);
        }

        public Task<HashSet<Guid>> GetLikedPostIdsAsync(
            Guid userId,
            IReadOnlyCollection<Guid> postIds,
            CancellationToken cancellationToken = default)
        {
            GetLikedPostIdsCalls++;
            if (!_likesByUser.TryGetValue(userId, out var set))
            {
                return Task.FromResult(new HashSet<Guid>());
            }

            return Task.FromResult(postIds.Where(set.Contains).ToHashSet());
        }

        public Task AddInteractionAsync(CommunityInteraction interaction) => Task.CompletedTask;
        public Task RemoveInteractionAsync(CommunityInteraction interaction) => Task.CompletedTask;
        public Task<CommunityHashtag?> GetHashtagByNameAsync(string tagName) => Task.FromResult<CommunityHashtag?>(null);
        public Task AddHashtagAsync(CommunityHashtag hashtag) => Task.CompletedTask;
        public Task AddPostTagAsync(CommunityPostTag postTag) => Task.CompletedTask;

        public Task<List<CommunityHashtag>> SearchHashtagsAsync(string keyword, int count)
        {
            LastSearchKeyword = keyword;
            return Task.FromResult(new List<CommunityHashtag>());
        }

        public Task<List<CommunityHashtag>> GetTrendingHashtagsAsync(int count)
            => Task.FromResult(new List<CommunityHashtag>());

        public Task<List<string>> GetHashtagsByPostIdAsync(Guid postId)
        {
            GetHashtagsByPostIdCalls++;
            return Task.FromResult(_tagsByPost.GetValueOrDefault(postId) ?? new List<string>());
        }

        public Task<Dictionary<Guid, List<string>>> GetHashtagsByPostIdsAsync(
            IReadOnlyCollection<Guid> postIds,
            CancellationToken cancellationToken = default)
        {
            GetHashtagsByPostIdsCalls++;
            var dict = postIds.ToDictionary(id => id, id => _tagsByPost.GetValueOrDefault(id) ?? new List<string>());
            return Task.FromResult(dict);
        }

        public Task<PagedResult<CommunityComment>> GetCommentsByPostIdAsync(Guid postId, int pageIndex, int pageSize)
            => Task.FromResult(new PagedResult<CommunityComment>(new List<CommunityComment>(), 0, pageIndex, pageSize));

        public Task AddCommentAsync(CommunityComment comment) => Task.CompletedTask;
    }
}
