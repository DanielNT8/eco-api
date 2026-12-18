using EcoBO.Common;
using EcoBO.Exceptions;
using EcoService.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcoAPI.Controllers
{
    [Route("api/media")]
    [ApiController]
    [Authorize]
    public class MediaController : ControllerBase
    {
        private readonly IMediaService _mediaService;
        private readonly ILogger<MediaController> _logger;

        public MediaController(IMediaService mediaService, ILogger<MediaController> logger)
        {
            _mediaService = mediaService;
            _logger = logger;
        }

        [HttpPost("image")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> UploadImage(IFormFile file)
        {
            if (file == null || file.Length == 0)
                throw new BusinessRuleException(ErrorCodes.MEDIA_FILE_REQUIRED, "Media file is required.");

            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
                throw new BusinessRuleException(ErrorCodes.MEDIA_INVALID_FILE_TYPE, "Unsupported media file format.");

            var result = await _mediaService.UploadImageAsync(file);

            if (result.Error != null)
            {
                _logger.LogError("Cloudinary image upload failed: {ErrorMessage}", result.Error.Message);
                throw new ExternalServiceException(ErrorCodes.MEDIA_UPLOAD_FAILED, "Media upload failed.");
            }

            return Ok(new
            {
                url = result.SecureUrl.AbsoluteUri,
                publicId = result.PublicId
            });
        }

        [HttpPost("video")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> UploadVideo(IFormFile file)
        {
            if (file == null || file.Length == 0)
                throw new BusinessRuleException(ErrorCodes.MEDIA_FILE_REQUIRED, "Media file is required.");

            var allowedExtensions = new[] { ".mp4", ".mov", ".avi", ".webm" };
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
                throw new BusinessRuleException(ErrorCodes.MEDIA_INVALID_FILE_TYPE, "Unsupported media file format.");

            if (file.Length > 50 * 1024 * 1024)
                throw new BusinessRuleException(ErrorCodes.MEDIA_FILE_TOO_LARGE, "Media file exceeds maximum allowed size.");

            var result = await _mediaService.UploadVideoAsync(file);

            if (result.Error != null)
            {
                _logger.LogError("Cloudinary video upload failed: {ErrorMessage}", result.Error.Message);
                throw new ExternalServiceException(ErrorCodes.MEDIA_UPLOAD_FAILED, "Media upload failed.");
            }

            return Ok(new
            {
                url = result.SecureUrl.AbsoluteUri,
                publicId = result.PublicId
            });
        }
    }
}
