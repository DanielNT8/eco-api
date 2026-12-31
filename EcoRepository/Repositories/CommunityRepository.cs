using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.Models;
using EcoRepository.Interfaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EcoRepository.Repositories
{
    public class CommunityRepository : ICommunityRepository
    {
        private readonly EcoDbContext _context;

        public CommunityRepository(EcoDbContext context)
        {
            _context = context;
        }

        // --- POSTS ---
        public async Task<PagedResult<CommunityPost>> GetPostsAsync(PostFilterRequest filter)
        {
            var query = _context.CommunityPosts
                .AsNoTracking()
                .Include(p => p.User)
                .Where(p => p.DeletedAt == null);

            if (!string.IsNullOrEmpty(filter.Status))
                query = query.Where(p => p.Status == filter.Status);

            if (filter.UserId.HasValue)
                query = query.Where(p => p.UserId == filter.UserId);

            if (!string.IsNullOrEmpty(filter.Keyword))
            {
                string kw = filter.Keyword.ToLower();
                query = query.Where(p => p.Title.ToLower().Contains(kw) || p.Content.ToLower().Contains(kw));
            }

            if (!string.IsNullOrWhiteSpace(filter.Tag))
            {
                string tagSearch = filter.Tag.Trim().TrimStart('#').ToLowerInvariant();
                if (!string.IsNullOrEmpty(tagSearch))
                {
                    query = query.Where(p => p.CommunityPostTags.Any(pt => pt.Hashtag.TagName == tagSearch));
                }
            }

            query = filter.IsDescending
                ? query.OrderByDescending(p => p.CreatedAt)
                : query.OrderBy(p => p.CreatedAt);

            int totalCount = await query.CountAsync();
            var items = await query
                .Skip((filter.PageIndex - 1) * filter.PageSize)
                .Take(filter.PageSize)
                .ToListAsync();

            return new PagedResult<CommunityPost>(items, totalCount, filter.PageIndex, filter.PageSize);
        }

        public async Task<CommunityPost?> GetPostByIdAsync(Guid id)
        {
            return await _context.CommunityPosts
                .Include(p => p.User)
                .FirstOrDefaultAsync(p => p.Id == id && p.DeletedAt == null);
        }

        public async Task<CommunityPost?> GetPostBySlugAsync(string slug)
        {
            return await _context.CommunityPosts
                .AsNoTracking()
                .Include(p => p.User)
                // Include Tag để hiển thị chi tiết bài viết
                .Include(p => p.CommunityPostTags).ThenInclude(pt => pt.Hashtag)
                .FirstOrDefaultAsync(p => p.Slug == slug && p.DeletedAt == null);
        }

        public async Task AddPostAsync(CommunityPost post)
        {
            await _context.CommunityPosts.AddAsync(post);
            await _context.SaveChangesAsync();
        }

        public async Task UpdatePostAsync(CommunityPost post)
        {
            _context.CommunityPosts.Update(post);
            await _context.SaveChangesAsync();
        }

        public async Task IncrementPostViewCountAsync(Guid postId, CancellationToken cancellationToken = default)
        {
            await _context.CommunityPosts
                .Where(p => p.Id == postId && p.DeletedAt == null)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.ViewCount, p => (p.ViewCount ?? 0) + 1),
                    cancellationToken);
        }

        public async Task<Guid?> GetPostAuthorIdAsync(Guid postId, CancellationToken cancellationToken = default)
        {
            return await _context.CommunityPosts
                .AsNoTracking()
                .Where(p => p.Id == postId && p.DeletedAt == null)
                .Select(p => (Guid?)p.UserId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task CreatePostWithHashtagsAsync(
            CommunityPost post,
            IReadOnlyList<string> normalizedTagNames,
            CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();

                await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

                await _context.CommunityPosts.AddAsync(post, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);

                if (normalizedTagNames.Count > 0)
                {
                    var nowUtc = DateTime.UtcNow;
                    var tagNamesParam = new NpgsqlParameter("tagNames", NpgsqlDbType.Array | NpgsqlDbType.Varchar)
                    {
                        Value = normalizedTagNames.ToArray()
                    };
                    var nowParam = new NpgsqlParameter("now", NpgsqlDbType.TimestampTz)
                    {
                        Value = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)
                    };

                    const string sql = """
                        INSERT INTO userservices.community_hashtags (id, tag_name, usage_count, created_at)
                        SELECT gen_random_uuid(), t.tag_name, 1, @now
                        FROM unnest(@tagNames) AS t(tag_name)
                        ORDER BY t.tag_name
                        ON CONFLICT (tag_name)
                        DO UPDATE SET usage_count = COALESCE(userservices.community_hashtags.usage_count, 0) + 1
                        RETURNING id AS "Value"
                        """;

                    var hashtagIds = await _context.Database
                        .SqlQueryRaw<Guid>(sql, tagNamesParam, nowParam)
                        .ToListAsync(cancellationToken);

                    var postTags = hashtagIds.Select(tagId => new CommunityPostTag
                    {
                        PostId = post.Id,
                        HashtagId = tagId,
                        CreatedAt = nowUtc
                    });

                    await _context.CommunityPostTags.AddRangeAsync(postTags, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            });
        }

        public async Task<bool> SoftDeletePostWithHashtagDecrementAsync(
            Guid postId,
            DateTime deletedAtUtc,
            CancellationToken cancellationToken = default)
        {
            var utcDeletedAt = DateTime.SpecifyKind(deletedAtUtc, DateTimeKind.Utc);
            var strategy = _context.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

                var rowsAffected = await _context.CommunityPosts
                    .Where(p => p.Id == postId && p.DeletedAt == null)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(p => p.DeletedAt, utcDeletedAt)
                              .SetProperty(p => p.Status, "DELETED")
                              .SetProperty(p => p.UpdatedAt, utcDeletedAt),
                        cancellationToken);

                if (rowsAffected == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return false;
                }

                var hashtagIds = await _context.CommunityPostTags
                    .AsNoTracking()
                    .Where(pt => pt.PostId == postId)
                    .Select(pt => pt.HashtagId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                if (hashtagIds.Count > 0)
                {
                    var hashtagIdsParam = new NpgsqlParameter("hashtagIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                    {
                        Value = hashtagIds.ToArray()
                    };

                    // Lock rows in ascending tag_name order to match CreatePostWithHashtagsAsync and prevent 40P01 deadlocks.
                    const string decrementSql = """
                        WITH locked AS (
                            SELECT id
                            FROM userservices.community_hashtags
                            WHERE id = ANY(@hashtagIds)
                            ORDER BY tag_name
                            FOR UPDATE
                        )
                        UPDATE userservices.community_hashtags AS h
                        SET usage_count = GREATEST(COALESCE(h.usage_count, 0) - 1, 0)
                        FROM locked
                        WHERE h.id = locked.id
                        """;

                    await _context.Database.ExecuteSqlRawAsync(decrementSql, new[] { hashtagIdsParam }, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return true;
            });
        }

        // --- HASHTAGS ---
        public async Task<CommunityHashtag?> GetHashtagByNameAsync(string tagName)
        {
            return await _context.CommunityHashtags.FirstOrDefaultAsync(h => h.TagName == tagName);
        }

        public async Task AddHashtagAsync(CommunityHashtag hashtag)
        {
            await _context.CommunityHashtags.AddAsync(hashtag);
            await _context.SaveChangesAsync();
        }

        public async Task AddPostTagAsync(CommunityPostTag postTag)
        {
            await _context.CommunityPostTags.AddAsync(postTag);
            await _context.SaveChangesAsync();
        }

        public async Task<List<string>> GetHashtagsByPostIdAsync(Guid postId)
        {
            return await _context.CommunityPostTags
                .AsNoTracking()
                .Where(pt => pt.PostId == postId)
                .Select(pt => pt.Hashtag.TagName)
                .ToListAsync();
        }

        public async Task<Dictionary<Guid, List<string>>> GetHashtagsByPostIdsAsync(
            IReadOnlyCollection<Guid> postIds,
            CancellationToken cancellationToken = default)
        {
            if (postIds.Count == 0)
                return new Dictionary<Guid, List<string>>();

            var rows = await _context.CommunityPostTags
                .AsNoTracking()
                .Where(pt => postIds.Contains(pt.PostId))
                .Select(pt => new { pt.PostId, pt.Hashtag.TagName })
                .ToListAsync(cancellationToken);

            return rows
                .GroupBy(r => r.PostId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.TagName).ToList());
        }

        public async Task<List<CommunityHashtag>> SearchHashtagsAsync(string keyword, int count)
        {
            // Keyword đã được xử lý bỏ # ở Service
            return await _context.CommunityHashtags
                .AsNoTracking()
                .Where(h => h.TagName.ToLower().Contains(keyword))
                .OrderByDescending(h => h.UsageCount)
                .Take(count)
                .ToListAsync();
        }

        public async Task<List<CommunityHashtag>> GetTrendingHashtagsAsync(int count)
        {
            return await _context.CommunityHashtags
                .AsNoTracking()
                .Where(h => (h.UsageCount ?? 0) > 0)
                .OrderByDescending(h => h.UsageCount)
                .ThenBy(h => h.TagName)
                .Take(count)
                .ToListAsync();
        }

        // --- INTERACTIONS ---
        public async Task<CommunityInteraction?> GetInteractionAsync(Guid userId, Guid targetId, string type)
        {
            return await _context.CommunityInteractions
                .FirstOrDefaultAsync(x => x.UserId == userId && x.TargetId == targetId && x.TargetType == type);
        }

        public async Task<HashSet<Guid>> GetLikedPostIdsAsync(
            Guid userId,
            IReadOnlyCollection<Guid> postIds,
            CancellationToken cancellationToken = default)
        {
            if (postIds.Count == 0)
                return new HashSet<Guid>();

            var likedIds = await _context.CommunityInteractions
                .AsNoTracking()
                .Where(x => x.UserId == userId
                    && x.TargetType == "POST"
                    && x.InteractionType == "LIKE"
                    && postIds.Contains(x.TargetId))
                .Select(x => x.TargetId)
                .ToListAsync(cancellationToken);

            return likedIds.ToHashSet();
        }

        public async Task AddInteractionAsync(CommunityInteraction interaction)
        {
            await _context.CommunityInteractions.AddAsync(interaction);
            await _context.SaveChangesAsync();
        }

        public async Task RemoveInteractionAsync(CommunityInteraction interaction)
        {
            _context.CommunityInteractions.Remove(interaction);
            await _context.SaveChangesAsync();
        }

        // --- COMMENTS ---
        public async Task<PagedResult<CommunityComment>> GetCommentsByPostIdAsync(Guid postId, int pageIndex, int pageSize)
        {
            var query = _context.CommunityComments
                .AsNoTracking()
                .Where(c => c.PostId == postId)
                .Include(c => c.User)
                .OrderBy(c => c.CreatedAt);

            int total = await query.CountAsync();
            var items = await query.Skip((pageIndex - 1) * pageSize).Take(pageSize).ToListAsync();

            return new PagedResult<CommunityComment>(items, total, pageIndex, pageSize);
        }

        public async Task AddCommentAsync(CommunityComment comment)
        {
            await _context.CommunityComments.AddAsync(comment);
            await _context.SaveChangesAsync();
        }
    }
}
