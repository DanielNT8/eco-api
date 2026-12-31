using EcoAPI.Tests.Fixtures;
using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoRepository.Repositories;
using EcoService.Services;
using Microsoft.EntityFrameworkCore;

namespace EcoAPI.Tests;

[Collection("PostgresIntegration")]
[Trait("Category", "Integration")]
public sealed class CommunityRepositoryIntegrationTests
{
    private readonly PostgresTestContainerFixture _fixture;

    public CommunityRepositoryIntegrationTests(PostgresTestContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetPostsAsync_ExecutesConstantO1SqlQueries_AndNormalizesFilterTag_AndHandlesNullSearch()
    {
        await _fixture.ResetDatabaseAsync();

        var authorId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();

        await using (var seedDb = _fixture.CreateDbContext())
        {
            seedDb.Users.AddRange(
                new User { Id = authorId, Username = "author1", Email = "author1@eco.test", Role = "user", Status = 1 },
                new User { Id = viewerId, Username = "viewer1", Email = "viewer1@eco.test", Role = "user", Status = 1 });

            var ecoTag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "eco", UsageCount = 20, CreatedAt = DateTime.UtcNow };
            var greenTag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "green", UsageCount = 20, CreatedAt = DateTime.UtcNow };
            seedDb.CommunityHashtags.AddRange(ecoTag, greenTag);

            for (var i = 0; i < 20; i++)
            {
                var postId = Guid.NewGuid();
                seedDb.CommunityPosts.Add(new CommunityPost
                {
                    Id = postId,
                    UserId = authorId,
                    Title = $"Post {i}",
                    Slug = $"post-{i}",
                    Content = $"Content {i}",
                    Status = "PUBLISHED",
                    CreatedAt = DateTime.UtcNow.AddMinutes(i),
                    UpdatedAt = DateTime.UtcNow.AddMinutes(i),
                    ViewCount = 0,
                    LikeCount = i % 2 == 1 ? 1 : 0,
                    CommentCount = 0
                });

                seedDb.CommunityPostTags.AddRange(
                    new CommunityPostTag { PostId = postId, HashtagId = ecoTag.Id, CreatedAt = DateTime.UtcNow },
                    new CommunityPostTag { PostId = postId, HashtagId = greenTag.Id, CreatedAt = DateTime.UtcNow });

                if (i % 2 == 1)
                {
                    seedDb.CommunityInteractions.Add(new CommunityInteraction
                    {
                        Id = Guid.NewGuid(),
                        UserId = viewerId,
                        TargetId = postId,
                        TargetType = "POST",
                        InteractionType = "LIKE",
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            await seedDb.SaveChangesAsync();
        }

        // Empty page -> 2 SQL queries
        var emptyCount = await MeasureGetPostsSqlCountAsync(pageIndex: 99, pageSize: 20, currentUserId: viewerId, expectedItems: 0);
        Assert.Equal(2, emptyCount.SqlCount);

        // Anonymous pageSize = 1 vs 20 -> 3 SQL queries each
        var anon1 = await MeasureGetPostsSqlCountAsync(pageIndex: 1, pageSize: 1, currentUserId: null, expectedItems: 1);
        var anon20 = await MeasureGetPostsSqlCountAsync(pageIndex: 1, pageSize: 20, currentUserId: null, expectedItems: 20);
        Assert.Equal(3, anon1.SqlCount);
        Assert.Equal(3, anon20.SqlCount);
        Assert.All(anon20.Items, p => Assert.Equal(2, p.Hashtags.Count));
        Assert.All(anon20.Items, p => Assert.False(p.IsLikedByCurrentUser));

        // Authenticated pageSize = 1 vs 20 -> 4 SQL queries each
        var auth1 = await MeasureGetPostsSqlCountAsync(pageIndex: 1, pageSize: 1, currentUserId: viewerId, expectedItems: 1);
        var auth20 = await MeasureGetPostsSqlCountAsync(pageIndex: 1, pageSize: 20, currentUserId: viewerId, expectedItems: 20);
        Assert.Equal(4, auth1.SqlCount);
        Assert.Equal(4, auth20.SqlCount);
        Assert.True(auth1.Items.Single().IsLikedByCurrentUser);
        Assert.Equal(10, auth20.Items.Count(p => p.IsLikedByCurrentUser));
        Assert.Equal(10, auth20.Items.Count(p => !p.IsLikedByCurrentUser));
        Assert.All(auth20.Items, p => Assert.Equal(new[] { "eco", "green" }, p.Hashtags.OrderBy(t => t)));

        // Tag filter normalization ("#ECO") & null/whitespace SearchHashtagsAsync
        await using var checkDb = _fixture.CreateDbContext();
        var checkService = new CommunityService(new CommunityRepository(checkDb));
        var tagFiltered = await checkService.GetPostsAsync(new PostFilterRequest { Tag = "  #ECO ", PageIndex = 1, PageSize = 5 }, null);
        Assert.Equal(20, tagFiltered.TotalCount);
        Assert.Equal(5, tagFiltered.Items.Count);

        var searchNull = await checkService.SearchHashtagsAsync(null!);
        var searchBlank = await checkService.SearchHashtagsAsync("   #  ");
        Assert.Equal(2, searchNull.Count);
        Assert.Equal(2, searchBlank.Count);
    }

    [Fact]
    public async Task GetEventsAsync_ExecutesConstantO1SqlQueries_AndPopulatesIsRegistered()
    {
        await _fixture.ResetDatabaseAsync();

        var userId = Guid.NewGuid();

        await using (var seedDb = _fixture.CreateDbContext())
        {
            seedDb.Users.Add(new User { Id = userId, Username = "eventuser", Email = "eventuser@eco.test", Role = "user", Status = 1 });

            for (var i = 0; i < 15; i++)
            {
                var eventId = Guid.NewGuid();
                seedDb.CommunityEvents.Add(new CommunityEvent
                {
                    Id = eventId,
                    Title = $"Event {i}",
                    Slug = $"event-{i}",
                    Location = "HCMC",
                    StartDate = DateTime.UtcNow.AddDays(i + 1),
                    EndDate = DateTime.UtcNow.AddDays(i + 2),
                    CurrentParticipants = i % 2 == 0 ? 1 : 0,
                    Status = "PUBLISHED",
                    CreatedAt = DateTime.UtcNow
                });

                if (i % 2 == 0)
                {
                    seedDb.EventRegistrations.Add(new EventRegistration
                    {
                        Id = Guid.NewGuid(),
                        EventId = eventId,
                        UserId = userId,
                        ParticipantName = "Event User",
                        ParticipantEmail = "eventuser@eco.test",
                        Status = "REGISTERED",
                        RegisteredAt = DateTime.UtcNow
                    });
                }
            }

            await seedDb.SaveChangesAsync();
        }

        var anon1 = await MeasureGetEventsSqlCountAsync(pageSize: 1, currentUserId: null, expectedItems: 1);
        var anon15 = await MeasureGetEventsSqlCountAsync(pageSize: 15, currentUserId: null, expectedItems: 15);
        Assert.Equal(2, anon1.SqlCount);
        Assert.Equal(2, anon15.SqlCount);
        Assert.All(anon15.Items, e => Assert.False(e.IsRegistered));

        var auth1 = await MeasureGetEventsSqlCountAsync(pageSize: 1, currentUserId: userId, expectedItems: 1);
        var auth15 = await MeasureGetEventsSqlCountAsync(pageSize: 15, currentUserId: userId, expectedItems: 15);
        Assert.Equal(3, auth1.SqlCount);
        Assert.Equal(3, auth15.SqlCount);
        Assert.True(auth1.Items.Single().IsRegistered);
        Assert.Equal(8, auth15.Items.Count(e => e.IsRegistered));
        Assert.Equal(7, auth15.Items.Count(e => !e.IsRegistered));
    }

    [Fact]
    public async Task GetPostDetailBySlugAsync_ReturnsIncludedTags_IncrementsViewCountAtomically_AndRejectsSoftDeleted()
    {
        await _fixture.ResetDatabaseAsync();

        var authorId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        var activePostId = Guid.NewGuid();
        var deletedPostId = Guid.NewGuid();

        await using (var seedDb = _fixture.CreateDbContext())
        {
            seedDb.Users.AddRange(
                new User { Id = authorId, Username = "detailauthor", Email = "detailauthor@eco.test", Role = "user", Status = 1 },
                new User { Id = viewerId, Username = "detailviewer", Email = "detailviewer@eco.test", Role = "user", Status = 1 });

            var tag1 = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "nature", UsageCount = 1, CreatedAt = DateTime.UtcNow };
            var tag2 = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "recycle", UsageCount = 1, CreatedAt = DateTime.UtcNow };
            seedDb.CommunityHashtags.AddRange(tag1, tag2);

            seedDb.CommunityPosts.AddRange(
                new CommunityPost
                {
                    Id = activePostId,
                    UserId = authorId,
                    Title = "Detail Post",
                    Slug = "detail-post",
                    Content = "Detail body",
                    ViewCount = 4,
                    Status = "PUBLISHED",
                    CreatedAt = DateTime.UtcNow
                },
                new CommunityPost
                {
                    Id = deletedPostId,
                    UserId = authorId,
                    Title = "Deleted Detail Post",
                    Slug = "deleted-detail-post",
                    Content = "Deleted body",
                    ViewCount = 0,
                    Status = "DELETED",
                    DeletedAt = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow
                });

            seedDb.CommunityPostTags.AddRange(
                new CommunityPostTag { PostId = activePostId, HashtagId = tag1.Id, CreatedAt = DateTime.UtcNow },
                new CommunityPostTag { PostId = activePostId, HashtagId = tag2.Id, CreatedAt = DateTime.UtcNow });

            seedDb.CommunityInteractions.Add(new CommunityInteraction
            {
                Id = Guid.NewGuid(),
                UserId = viewerId,
                TargetId = activePostId,
                TargetType = "POST",
                InteractionType = "LIKE",
                CreatedAt = DateTime.UtcNow
            });

            await seedDb.SaveChangesAsync();
        }

        await using (var db = _fixture.CreateDbContext())
        {
            var service = new CommunityService(new CommunityRepository(db));
            var dto = await service.GetPostDetailBySlugAsync("detail-post", viewerId);

            Assert.Equal(5, dto.ViewCount);
            Assert.True(dto.IsLikedByCurrentUser);
            Assert.Equal(new[] { "nature", "recycle" }, dto.Hashtags.OrderBy(t => t));

            var ex = await Assert.ThrowsAsync<NotFoundException>(
                () => service.GetPostDetailBySlugAsync("deleted-detail-post", viewerId));
            Assert.Equal(ErrorCodes.POST_NOT_FOUND, ex.ErrorCode);
        }

        await using (var verifyDb = _fixture.CreateDbContext())
        {
            var persisted = await verifyDb.CommunityPosts.AsNoTracking().SingleAsync(p => p.Id == activePostId);
            Assert.Equal(5, persisted.ViewCount);
        }
    }

    [Fact]
    public async Task CreatePostAsync_ConcurrentSameNewTags_UpsertsWithout23505OrDeadlock_AndCountsAccurately()
    {
        await _fixture.ResetDatabaseAsync();

        var user1Id = Guid.NewGuid();
        var user2Id = Guid.NewGuid();

        await using (var seedDb = _fixture.CreateDbContext())
        {
            seedDb.Users.AddRange(
                new User { Id = user1Id, Username = "concurrent1", Email = "concurrent1@eco.test", Role = "user", Status = 1 },
                new User { Id = user2Id, Username = "concurrent2", Email = "concurrent2@eco.test", Role = "user", Status = 1 });
            await seedDb.SaveChangesAsync();
        }

        await using var db1 = _fixture.CreateDbContext();
        await using var db2 = _fixture.CreateDbContext();
        var service1 = new CommunityService(new CommunityRepository(db1));
        var service2 = new CommunityService(new CommunityRepository(db2));

        var task1 = service1.CreatePostAsync(user1Id, new CreatePostRequest
        {
            Title = "Concurrent Post One",
            Content = "Body one",
            Hashtags = ["#eco", "GREEN", "eco"]
        });

        var task2 = service2.CreatePostAsync(user2Id, new CreatePostRequest
        {
            Title = "Concurrent Post Two",
            Content = "Body two",
            Hashtags = ["green", "#Eco"]
        });

        await Task.WhenAll(task1, task2);

        await using var verifyDb = _fixture.CreateDbContext();
        var tags = await verifyDb.CommunityHashtags
            .AsNoTracking()
            .OrderBy(t => t.TagName)
            .ToListAsync();

        Assert.Equal(2, tags.Count);
        Assert.Equal("eco", tags[0].TagName);
        Assert.Equal(2, tags[0].UsageCount);
        Assert.Equal("green", tags[1].TagName);
        Assert.Equal(2, tags[1].UsageCount);

        var posts = await verifyDb.CommunityPosts
            .AsNoTracking()
            .Include(p => p.CommunityPostTags)
            .ToListAsync();

        Assert.Equal(2, posts.Count);
        Assert.All(posts, p => Assert.Equal(2, p.CommunityPostTags.Count));
    }

    [Fact]
    public async Task DeletePostAsync_SoftDeletes_FloorsTagUsageAtZero_HidesZeroTrending_AndHandlesParallelDoubleDelete()
    {
        await _fixture.ResetDatabaseAsync();

        var authorId = Guid.NewGuid();
        var singleDeletePostId = Guid.NewGuid();

        await using (var seedDb = _fixture.CreateDbContext())
        {
            seedDb.Users.Add(new User { Id = authorId, Username = "delauthor", Email = "delauthor@eco.test", Role = "user", Status = 1 });

            var oneTag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "single", UsageCount = 1, CreatedAt = DateTime.UtcNow };
            var zeroTag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "alreadyzero", UsageCount = 0, CreatedAt = DateTime.UtcNow };
            var activeTag = new CommunityHashtag { Id = Guid.NewGuid(), TagName = "active", UsageCount = 3, CreatedAt = DateTime.UtcNow };
            seedDb.CommunityHashtags.AddRange(oneTag, zeroTag, activeTag);

            seedDb.CommunityPosts.Add(new CommunityPost
            {
                Id = singleDeletePostId,
                UserId = authorId,
                Title = "To Soft Delete",
                Slug = "to-soft-delete",
                Content = "Body",
                Status = "PUBLISHED",
                CreatedAt = DateTime.UtcNow
            });

            seedDb.CommunityPostTags.AddRange(
                new CommunityPostTag { PostId = singleDeletePostId, HashtagId = oneTag.Id, CreatedAt = DateTime.UtcNow },
                new CommunityPostTag { PostId = singleDeletePostId, HashtagId = zeroTag.Id, CreatedAt = DateTime.UtcNow });

            await seedDb.SaveChangesAsync();
        }

        // Single soft-delete
        await using (var db = _fixture.CreateDbContext())
        {
            var repo = new CommunityRepository(db);
            var service = new CommunityService(repo);

            await service.DeletePostAsync(singleDeletePostId, authorId, isAdmin: false);

            var posts = await service.GetPostsAsync(new PostFilterRequest { PageIndex = 1, PageSize = 10 }, null);
            Assert.Empty(posts.Items);
            Assert.Null(await repo.GetPostBySlugAsync("to-soft-delete"));
            Assert.Null(await repo.GetPostByIdAsync(singleDeletePostId));

            var trending = await service.GetTrendingHashtagsAsync();
            Assert.Single(trending);
            Assert.Equal("active", trending[0].TagName);
        }

        await using (var verifySingleDb = _fixture.CreateDbContext())
        {
            var deletedPost = await verifySingleDb.CommunityPosts.AsNoTracking().SingleAsync(p => p.Id == singleDeletePostId);
            Assert.NotNull(deletedPost.DeletedAt);
            Assert.Equal("DELETED", deletedPost.Status);

            var singleTag = await verifySingleDb.CommunityHashtags.AsNoTracking().SingleAsync(h => h.TagName == "single");
            var zeroTag = await verifySingleDb.CommunityHashtags.AsNoTracking().SingleAsync(h => h.TagName == "alreadyzero");
            Assert.Equal(0, singleTag.UsageCount);
            Assert.Equal(0, zeroTag.UsageCount);
        }

        // Parallel double-delete
        await using (var createDb = _fixture.CreateDbContext())
        {
            var createService = new CommunityService(new CommunityRepository(createDb));
            await createService.CreatePostAsync(authorId, new CreatePostRequest
            {
                Title = "Parallel Delete Target",
                Content = "Body",
                Hashtags = ["parallel"]
            });
        }

        Guid parallelPostId;
        await using (var lookupDb = _fixture.CreateDbContext())
        {
            parallelPostId = await lookupDb.CommunityPosts
                .AsNoTracking()
                .Where(p => p.Title == "Parallel Delete Target")
                .Select(p => p.Id)
                .SingleAsync();
        }

        await using var delDb1 = _fixture.CreateDbContext();
        await using var delDb2 = _fixture.CreateDbContext();
        var delService1 = new CommunityService(new CommunityRepository(delDb1));
        var delService2 = new CommunityService(new CommunityRepository(delDb2));

        var results = await Task.WhenAll(
            TryDeleteAsync(delService1, parallelPostId, authorId),
            TryDeleteAsync(delService2, parallelPostId, authorId));

        Assert.Equal(1, results.Count(ex => ex is null));
        var loserEx = Assert.IsType<NotFoundException>(results.Single(ex => ex is not null));
        Assert.Equal(ErrorCodes.POST_NOT_FOUND, loserEx.ErrorCode);

        await using (var verifyParallelDb = _fixture.CreateDbContext())
        {
            var parallelTag = await verifyParallelDb.CommunityHashtags.AsNoTracking().SingleAsync(h => h.TagName == "parallel");
            Assert.Equal(0, parallelTag.UsageCount);
        }
    }

    private async Task<(int SqlCount, List<EcoBO.DTO.Community.Response.PostDto> Items)> MeasureGetPostsSqlCountAsync(
        int pageIndex,
        int pageSize,
        Guid? currentUserId,
        int expectedItems)
    {
        var counter = new SqlQueryCounterInterceptor();
        await using var db = _fixture.CreateDbContext(counter);
        var service = new CommunityService(new CommunityRepository(db));

        counter.Reset();
        var result = await service.GetPostsAsync(new PostFilterRequest { PageIndex = pageIndex, PageSize = pageSize }, currentUserId);
        var sqlCount = counter.Count;

        Assert.Equal(expectedItems, result.Items.Count);
        return (sqlCount, result.Items);
    }

    private async Task<(int SqlCount, List<EcoBO.DTO.Event.EventDto> Items)> MeasureGetEventsSqlCountAsync(
        int pageSize,
        Guid? currentUserId,
        int expectedItems)
    {
        var counter = new SqlQueryCounterInterceptor();
        await using var db = _fixture.CreateDbContext(counter);
        var service = new EventService(new EventRepository(db));

        counter.Reset();
        var result = await service.GetEventsAsync(string.Empty, page: 1, size: pageSize, currentUserId);
        var sqlCount = counter.Count;

        Assert.Equal(expectedItems, result.Items.Count);
        return (sqlCount, result.Items);
    }

    private static async Task<Exception?> TryDeleteAsync(CommunityService service, Guid postId, Guid userId)
    {
        try
        {
            await service.DeletePostAsync(postId, userId, isAdmin: false);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
