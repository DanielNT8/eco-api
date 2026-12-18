using EcoAPI.Infrastructure;
using EcoBO.Common;
using EcoBO.DTO.Event;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace EcoAPI.Controllers
{
    [Route("api/events")]
    [ApiController]
    public class EventController : ControllerBase
    {
        private readonly IEventService _service;

        public EventController(IEventService service)
        {
            _service = service;
        }

        [HttpGet]
        [ProducesResponseType(typeof(PagedResult<EventDto>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetEvents([FromQuery] string? keyword, [FromQuery] int page = 1)
        {
            page = Math.Max(1, page);
            Guid? userId = GetCurrentUserId();
            var result = await _service.GetEventsAsync(keyword, page, 10, userId);
            return Ok(result);
        }

        [HttpGet("{slug}")]
        [ProducesResponseType(typeof(EventDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetEventDetail(string slug)
        {
            Guid? userId = GetCurrentUserId();
            var result = await _service.GetEventDetailAsync(slug, userId);
            return Ok(result);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> CreateEvent([FromBody] CreateEventRequest request)
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId))
            {
                return ProblemDetailsHelper.CreateObjectResult(
                    HttpContext,
                    StatusCodes.Status401Unauthorized,
                    ErrorCodes.AUTH_UNAUTHORIZED,
                    "Unauthorized",
                    "Authentication is required or the access token is invalid.");
            }

            await _service.CreateEventAsync(adminId, request);
            return Ok(new { message = "Event created successfully." });
        }

        [HttpPost("{id}/join")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> JoinEvent(Guid id, [FromBody] JoinEventRequest request)
        {
            Guid? userId = GetCurrentUserId();
            await _service.JoinEventAsync(id, userId, request);
            return Ok(new { message = "Registered for event successfully." });
        }

        private Guid? GetCurrentUserId()
        {
            if (User.Identity?.IsAuthenticated == true &&
                Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id))
            {
                return id;
            }
            return null;
        }
    }
}