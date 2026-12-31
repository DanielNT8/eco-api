using EcoAPI.Infrastructure;
using EcoBO.Common;
using EcoBO.DTO.Community.Request;
using EcoBO.DTO.Community.Response;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace EcoAPI.Controllers
{
    [Route("api/community")]
    [ApiController]
    public class CommunityController : ControllerBase
    {
        private readonly ICommunityService _service;

        public CommunityController(ICommunityService service)
        {
            _service = service;
        }

        // GET: /api/community/posts?tag=#eco&pageIndex=1
        [HttpGet("posts")]
        [ProducesResponseType(typeof(PagedResult<PostDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetPosts([FromQuery] PostFilterRequest filter)
        {
            Guid? userId = TryGetCurrentUserId();
            var result = await _service.GetPostsAsync(filter, userId);
            return Ok(result);
        }

        // POST: /api/community/posts
        [Authorize]
        [HttpPost("posts")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> CreatePost([FromBody] CreatePostRequest request)
        {
            if (!TryGetRequiredUserId(out var userId))
            {
                return ProblemDetailsHelper.CreateObjectResult(
                    HttpContext,
                    StatusCodes.Status401Unauthorized,
                    ErrorCodes.AUTH_UNAUTHORIZED,
                    "Unauthorized",
                    "Authentication is required or the access token is invalid.");
            }

            await _service.CreatePostAsync(userId, request);
            return Ok(new { message = "Post created successfully" });
        }

        // POST: /api/community/posts/{id}/like
        [Authorize]
        [HttpPost("posts/{id}/like")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> ToggleLike(Guid id)
        {
            if (!TryGetRequiredUserId(out var userId))
            {
                return ProblemDetailsHelper.CreateObjectResult(
                    HttpContext,
                    StatusCodes.Status401Unauthorized,
                    ErrorCodes.AUTH_UNAUTHORIZED,
                    "Unauthorized",
                    "Authentication is required or the access token is invalid.");
            }

            await _service.ToggleLikeAsync(userId, id);
            return Ok(new { message = "Success" });
        }

        [HttpGet("posts/{slug}")]
        [ProducesResponseType(typeof(PostDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetPostBySlug(string slug)
        {
            Guid? userId = TryGetCurrentUserId();
            var result = await _service.GetPostDetailBySlugAsync(slug, userId);
            return Ok(result);
        }

        // DELETE: /api/community/posts/{id}
        [Authorize]
        [HttpDelete("posts/{id}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> DeletePost(Guid id)
        {
            if (!TryGetRequiredUserId(out var userId))
            {
                return ProblemDetailsHelper.CreateObjectResult(
                    HttpContext,
                    StatusCodes.Status401Unauthorized,
                    ErrorCodes.AUTH_UNAUTHORIZED,
                    "Unauthorized",
                    "Authentication is required or the access token is invalid.");
            }

            bool isAdmin = User.IsInRole("Admin");
            await _service.DeletePostAsync(id, userId, isAdmin);
            return NoContent();
        }

        // GET: /api/community/hashtags/search?keyword=eco
        [HttpGet("hashtags/search")]
        [ProducesResponseType(typeof(List<HashtagDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> SearchHashtags([FromQuery] string keyword)
        {
            var result = await _service.SearchHashtagsAsync(keyword);
            return Ok(result);
        }

        [HttpGet("hashtags/trending")]
        [ProducesResponseType(typeof(List<HashtagDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetTrendingHashtags()
        {
            var result = await _service.GetTrendingHashtagsAsync();
            return Ok(result);
        }

        [HttpGet("posts/{postId}/comments")]
        [ProducesResponseType(typeof(PagedResult<CommentDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetComments(Guid postId, [FromQuery] int page = 1, [FromQuery] int size = 10)
        {
            page = Math.Max(1, page);
            size = Math.Clamp(size, 1, 100);

            var result = await _service.GetCommentsAsync(postId, page, size);
            return Ok(result);
        }

        [Authorize]
        [HttpPost("comments")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> CreateComment([FromBody] CreateCommentRequest request)
        {
            if (!TryGetRequiredUserId(out var userId))
            {
                return ProblemDetailsHelper.CreateObjectResult(
                    HttpContext,
                    StatusCodes.Status401Unauthorized,
                    ErrorCodes.AUTH_UNAUTHORIZED,
                    "Unauthorized",
                    "Authentication is required or the access token is invalid.");
            }

            await _service.CreateCommentAsync(userId, request);
            return Ok(new { message = "Comment created successfully" });
        }

        private Guid? TryGetCurrentUserId()
        {
            if (User.Identity?.IsAuthenticated == true &&
                Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                return userId;
            }

            return null;
        }

        private bool TryGetRequiredUserId(out Guid userId)
            => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
