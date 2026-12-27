using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.DTO.Community.Response;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoRepository.Interfaces;
using EcoService.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EcoService.Services
{
    public class CommunityService : ICommunityService
    {
        private readonly ICommunityRepository _repo;

        public CommunityService(ICommunityRepository repo)
        {
            _repo = repo;
        }

        // --- 1. POSTS ---
        public async Task<PagedResult<PostDto>> GetPostsAsync(PostFilterRequest filter, Guid? currentUserId)
        {
            var pagedEntities = await _repo.GetPostsAsync(filter);
            var postIds = pagedEntities.Items.Select(p => p.Id).ToList();

            var hashtagsByPostId = postIds.Count > 0
                ? await _repo.GetHashtagsByPostIdsAsync(postIds)
                : new Dictionary<Guid, List<string>>();

            var likedPostIds = (postIds.Count > 0 && currentUserId.HasValue)
                ? await _repo.GetLikedPostIdsAsync(currentUserId.Value, postIds)
                : new HashSet<Guid>();

            var dtos = pagedEntities.Items.Select(entity => new PostDto
            {
                Id = entity.Id,
                Title = entity.Title,
                Slug = entity.Slug,
                Content = entity.Content,
                ThumbnailUrl = entity.ThumbnailUrl,
                MediaUrls = entity.MediaUrls ?? new List<string>(),
                Hashtags = hashtagsByPostId.GetValueOrDefault(entity.Id) ?? new List<string>(),

                ViewCount = entity.ViewCount ?? 0,
                LikeCount = entity.LikeCount ?? 0,
                CommentCount = entity.CommentCount ?? 0,
                CreatedAt = entity.CreatedAt ?? DateTime.UtcNow,

                AuthorId = entity.UserId,
                AuthorName = entity.User?.Username ?? "Unknown",
                AuthorAvatar = entity.User?.AvatarUrl,
                IsLikedByCurrentUser = likedPostIds.Contains(entity.Id)
            }).ToList();

            return new PagedResult<PostDto>(dtos, pagedEntities.TotalCount, pagedEntities.PageIndex, pagedEntities.PageSize);
        }

        public async Task<PostDto> GetPostDetailBySlugAsync(string slug, Guid? currentUserId)
        {
            var entity = await _repo.GetPostBySlugAsync(slug);
            if (entity == null)
                throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

            await _repo.IncrementPostViewCountAsync(entity.Id);

            var hashtags = entity.CommunityPostTags
                .Select(pt => pt.Hashtag.TagName)
                .ToList();

            bool isLiked = currentUserId.HasValue &&
                (await _repo.GetLikedPostIdsAsync(currentUserId.Value, new[] { entity.Id })).Contains(entity.Id);

            return new PostDto
            {
                Id = entity.Id,
                Title = entity.Title,
                Slug = entity.Slug,
                Content = entity.Content,
                ThumbnailUrl = entity.ThumbnailUrl,
                MediaUrls = entity.MediaUrls ?? new List<string>(),
                Hashtags = hashtags,

                ViewCount = (entity.ViewCount ?? 0) + 1,
                LikeCount = entity.LikeCount ?? 0,
                CommentCount = entity.CommentCount ?? 0,
                CreatedAt = entity.CreatedAt ?? DateTime.UtcNow,

                AuthorId = entity.UserId,
                AuthorName = entity.User?.Username ?? "Unknown",
                AuthorAvatar = entity.User?.AvatarUrl,
                IsLikedByCurrentUser = isLiked
            };
        }

        public async Task CreatePostAsync(Guid userId, CreatePostRequest request)
        {
            var slug = GenerateSlug(request.Title);

            var post = new CommunityPost
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Title = request.Title,
                Slug = slug,
                Content = request.Content,
                MediaUrls = request.MediaUrls ?? new List<string>(),
                ThumbnailUrl = request.ThumbnailUrl,
                Status = "PUBLISHED",
                CreatedAt = DateTime.UtcNow,
                ViewCount = 0,
                LikeCount = 0,
                CommentCount = 0
            };

            var normalizedTags = (request.Hashtags ?? Enumerable.Empty<string>())
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim().TrimStart('#').ToLowerInvariant())
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToList();

            await _repo.CreatePostWithHashtagsAsync(post, normalizedTags);
        }

        public async Task DeletePostAsync(Guid postId, Guid currentUserId, bool isAdmin)
        {
            var authorId = await _repo.GetPostAuthorIdAsync(postId);
            if (authorId is null)
                throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

            if (!isAdmin && authorId.Value != currentUserId)
                throw new ForbiddenException(ErrorCodes.AUTH_FORBIDDEN, "You do not have permission to delete this post.");

            var deleted = await _repo.SoftDeletePostWithHashtagDecrementAsync(postId, DateTime.UtcNow);
            if (!deleted)
                throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");
        }

        // --- 2. HASHTAGS ---
        public async Task<List<HashtagDto>> SearchHashtagsAsync(string keyword)
        {
            keyword = (keyword ?? string.Empty).Trim().TrimStart('#').ToLowerInvariant();

            var tags = await _repo.SearchHashtagsAsync(keyword, 10);
            return tags.Select(t => new HashtagDto
            {
                Id = t.Id,
                TagName = t.TagName,
                UsageCount = t.UsageCount ?? 0
            }).ToList();
        }

        public async Task<List<HashtagDto>> GetTrendingHashtagsAsync()
        {
            var tags = await _repo.GetTrendingHashtagsAsync(5);
            return tags.Select(t => new HashtagDto
            {
                Id = t.Id,
                TagName = t.TagName,
                UsageCount = t.UsageCount ?? 0
            }).ToList();
        }

        // --- 3. COMMENTS ---
        public async Task<PagedResult<CommentDto>> GetCommentsAsync(Guid postId, int page, int size)
        {
            // Lấy danh sách comment phẳng từ DB (đã bao gồm thông tin User)
            var result = await _repo.GetCommentsByPostIdAsync(postId, page, size);

            var dtos = result.Items.Select(c => new CommentDto
            {
                Id = c.Id,
                PostId = c.PostId,
                Content = c.Content,
                MediaUrl = c.MediaUrl,
                CreatedAt = c.CreatedAt ?? DateTime.UtcNow,
                UserId = c.UserId,
                UserName = c.User?.Username ?? "Unknown",
                UserAvatar = c.User?.AvatarUrl,
                ParentCommentId = c.ParentCommentId
                // Replies: Frontend sẽ tự filter hoặc gọi API riêng nếu cần
            }).ToList();

            return new PagedResult<CommentDto>(dtos, result.TotalCount, result.PageIndex, result.PageSize);
        }

        public async Task CreateCommentAsync(Guid userId, CreateCommentRequest request)
        {
            var post = await _repo.GetPostByIdAsync(request.PostId);
            if (post == null)
                throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

            var comment = new CommunityComment
            {
                Id = Guid.NewGuid(),
                PostId = request.PostId,
                UserId = userId,
                Content = request.Content,
                MediaUrl = request.MediaUrl,
                ParentCommentId = request.ParentCommentId,
                CreatedAt = DateTime.UtcNow
            };

            await _repo.AddCommentAsync(comment);

            post.CommentCount = (post.CommentCount ?? 0) + 1;
            await _repo.UpdatePostAsync(post);
        }

        // --- 4. INTERACTIONS ---
        public async Task ToggleLikeAsync(Guid userId, Guid postId)
        {
            var post = await _repo.GetPostByIdAsync(postId);
            if (post == null)
                throw new NotFoundException(ErrorCodes.POST_NOT_FOUND, "Post not found.");

            var existingLike = await _repo.GetInteractionAsync(userId, postId, "POST");

            if (existingLike != null)
            {
                await _repo.RemoveInteractionAsync(existingLike);
                post.LikeCount = Math.Max(0, (post.LikeCount ?? 0) - 1);
            }
            else
            {
                var interaction = new CommunityInteraction
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    TargetId = postId,
                    TargetType = "POST",
                    InteractionType = "LIKE",
                    CreatedAt = DateTime.UtcNow
                };
                await _repo.AddInteractionAsync(interaction);
                post.LikeCount = (post.LikeCount ?? 0) + 1;
            }

            await _repo.UpdatePostAsync(post);
        }

        private string GenerateSlug(string title)
        {
            string slug = title.ToLower();
            slug = Regex.Replace(slug, @"[^a-z0-9\s-]", "");
            slug = Regex.Replace(slug, @"\s+", "-").Trim();
            return $"{slug}-{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        }
    }
}
