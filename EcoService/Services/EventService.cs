using EcoBO.Common;
using EcoBO.DTO.Event;
using EcoBO.Exceptions;
using EcoBO.Models;
using EcoRepository.Interfaces;
using EcoService.Interfaces;
using System.Text.RegularExpressions;

namespace EcoService.Services
{
    public class EventService : IEventService
    {
        private readonly IEventRepository _repo;

        public EventService(IEventRepository repo)
        {
            _repo = repo;
        }

        public async Task CreateEventAsync(Guid adminId, CreateEventRequest request)
        {
            // 1. Validate Business Logic
            if (request.StartDate >= request.EndDate)
                throw new BusinessRuleException(ErrorCodes.EVENT_INVALID_DATE_RANGE, "End date must be later than start date.");

            if (request.StartDate < DateTime.UtcNow)
                throw new BusinessRuleException(ErrorCodes.EVENT_IN_THE_PAST, "Cannot create an event in the past.");

            // 2. Map Entity
            var evt = new CommunityEvent
            {
                Id = Guid.NewGuid(),
                Title = request.Title,
                Slug = GenerateSlug(request.Title), // Hàm sinh slug từ title
                ThumbnailUrl = request.ThumbnailUrl,
                Description = request.Description,
                Location = request.Location,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                MaxParticipants = request.MaxParticipants,
                CurrentParticipants = 0,
                Status = "PUBLISHED", // Hoặc DRAFT nếu muốn duyệt
                CreatedBy = adminId,
                CreatedAt = DateTime.UtcNow
            };

            await _repo.AddEventAsync(evt);
        }

        public async Task JoinEventAsync(Guid eventId, Guid? userId, JoinEventRequest request)
        {
            var evt = await _repo.GetEventByIdAsync(eventId);
            if (evt == null)
                throw new NotFoundException(ErrorCodes.EVENT_NOT_FOUND, "Event not found.");

            // 1. Validate event availability
            if (evt.Status != "PUBLISHED")
                throw new BusinessRuleException(ErrorCodes.EVENT_NOT_PUBLISHED, "Event is not open for registration.");
            if (evt.EndDate < DateTime.UtcNow)
                throw new BusinessRuleException(ErrorCodes.EVENT_ENDED, "Event has already ended.");
            if (evt.MaxParticipants.HasValue && evt.CurrentParticipants >= evt.MaxParticipants.Value)
                throw new ConflictException(ErrorCodes.EVENT_FULL, "Event has reached maximum participant capacity.");

            // 2. Prevent duplicate registration
            if (userId.HasValue)
            {
                if (await _repo.IsUserRegisteredAsync(eventId, userId.Value))
                    throw new ConflictException(ErrorCodes.EVENT_ALREADY_REGISTERED, "You have already registered for this event.");
            }
            else
            {
                if (await _repo.IsEmailRegisteredAsync(eventId, request.ParticipantEmail))
                    throw new ConflictException(ErrorCodes.EVENT_ALREADY_REGISTERED, "You have already registered for this event.");
            }

            // 3. Tạo đăng ký
            var reg = new EventRegistration
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                UserId = userId, // Null nếu là Guest

                // Snapshot thông tin (Quan trọng: Luôn lưu lại để User có thể sửa đổi cho riêng sự kiện này)
                ParticipantName = request.ParticipantName,
                ParticipantEmail = request.ParticipantEmail,
                ParticipantPhone = request.ParticipantPhone,

                Status = "REGISTERED",
                RegisteredAt = DateTime.UtcNow
            };

            await _repo.AddRegistrationAsync(reg);

            // 4. Update số lượng người tham gia
            evt.CurrentParticipants++;
            await _repo.UpdateEventAsync(evt);
        }

        public async Task<PagedResult<EventDto>> GetEventsAsync(string keyword, int page, int size, Guid? currentUserId)
        {
            var result = await _repo.GetEventsAsync(keyword, "PUBLISHED", page, size);

            var eventIds = result.Items.Select(e => e.Id).ToList();
            var registeredEventIds = (currentUserId.HasValue && eventIds.Count > 0)
                ? await _repo.GetRegisteredEventIdsAsync(currentUserId.Value, eventIds)
                : new HashSet<Guid>();

            var dtos = result.Items.Select(item =>
            {
                var dto = MapToDto(item);
                dto.IsRegistered = registeredEventIds.Contains(item.Id);
                return dto;
            }).ToList();

            return new PagedResult<EventDto>(dtos, result.TotalCount, result.PageIndex, result.PageSize);
        }

        public async Task<EventDto> GetEventDetailAsync(string slug, Guid? currentUserId)
        {
            var item = await _repo.GetEventBySlugAsync(slug);
            if (item == null)
                throw new NotFoundException(ErrorCodes.EVENT_NOT_FOUND, "Event not found.");

            var dto = MapToDto(item);
            if (currentUserId.HasValue)
            {
                dto.IsRegistered = await _repo.IsUserRegisteredAsync(item.Id, currentUserId.Value);
            }
            return dto;
        }

        // Helper Methods
        private EventDto MapToDto(CommunityEvent e)
        {
            return new EventDto
            {
                Id = e.Id,
                Title = e.Title,
                Slug = e.Slug,
                ThumbnailUrl = e.ThumbnailUrl,
                Description = e.Description,
                Location = e.Location,
                StartDate = e.StartDate,
                EndDate = e.EndDate,
                MaxParticipants = e.MaxParticipants,
                CurrentParticipants = (int)e.CurrentParticipants,
                Status = e.Status
            };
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