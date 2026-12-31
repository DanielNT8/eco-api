using EcoBO.Common;
using EcoBO.Models;
using EcoRepository.Interfaces;
using EcoService.Services;

namespace EcoAPI.Tests;

public sealed class EventServiceTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public async Task GetEventsAsync_UsesO1BatchRegistrationCheck_RegardlessOfPageSize(int pageSize, bool authenticated)
    {
        var currentUserId = authenticated ? Guid.NewGuid() : (Guid?)null;
        var repo = new FakeEventRepository();
        var registeredEventId = repo.SeedEvents(pageSize).First();
        if (currentUserId.HasValue)
        {
            repo.SeedRegistrations(currentUserId.Value, registeredEventId);
        }

        var service = new EventService(repo);
        var result = await service.GetEventsAsync(string.Empty, page: 1, size: pageSize, currentUserId);

        Assert.Equal(pageSize, result.Items.Count);
        Assert.Equal(authenticated ? 1 : 0, repo.GetRegisteredEventIdsCalls);
        Assert.Equal(0, repo.IsUserRegisteredCalls);
        Assert.Equal(authenticated, result.Items.First(e => e.Id == registeredEventId).IsRegistered);
        if (pageSize > 1)
        {
            Assert.All(result.Items.Where(e => e.Id != registeredEventId), e => Assert.False(e.IsRegistered));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetEventsAsync_WhenEmptyPage_DoesNotCallGetRegisteredEventIds(bool authenticated)
    {
        var currentUserId = authenticated ? Guid.NewGuid() : (Guid?)null;
        var repo = new FakeEventRepository();
        var service = new EventService(repo);

        var result = await service.GetEventsAsync(string.Empty, page: 1, size: 10, currentUserId);

        Assert.Empty(result.Items);
        Assert.Equal(0, repo.GetRegisteredEventIdsCalls);
        Assert.Equal(0, repo.IsUserRegisteredCalls);
    }

    private sealed class FakeEventRepository : IEventRepository
    {
        private readonly List<CommunityEvent> _events = new();
        private readonly Dictionary<Guid, HashSet<Guid>> _registrationsByUser = new();

        public int GetRegisteredEventIdsCalls { get; private set; }
        public int IsUserRegisteredCalls { get; private set; }

        public List<Guid> SeedEvents(int count)
        {
            var ids = new List<Guid>(count);
            for (var i = 0; i < count; i++)
            {
                var id = Guid.NewGuid();
                _events.Add(new CommunityEvent
                {
                    Id = id,
                    Title = $"Event {i}",
                    Slug = $"event-{i}",
                    Location = "HCMC",
                    StartDate = DateTime.UtcNow.AddDays(i + 1),
                    EndDate = DateTime.UtcNow.AddDays(i + 2),
                    CurrentParticipants = 0,
                    Status = "PUBLISHED"
                });
                ids.Add(id);
            }

            return ids;
        }

        public void SeedRegistrations(Guid userId, params Guid[] eventIds)
        {
            if (!_registrationsByUser.TryGetValue(userId, out var set))
            {
                set = new HashSet<Guid>();
                _registrationsByUser[userId] = set;
            }

            foreach (var eventId in eventIds)
            {
                set.Add(eventId);
            }
        }

        public Task<PagedResult<CommunityEvent>> GetEventsAsync(string keyword, string status, int page, int size)
        {
            var items = _events
                .Where(e => string.IsNullOrEmpty(status) || e.Status == status)
                .Skip((page - 1) * size)
                .Take(size)
                .ToList();

            return Task.FromResult(new PagedResult<CommunityEvent>(items, _events.Count, page, size));
        }

        public Task<CommunityEvent> GetEventByIdAsync(Guid id)
            => Task.FromResult(_events.FirstOrDefault(e => e.Id == id)!);

        public Task<CommunityEvent> GetEventBySlugAsync(string slug)
            => Task.FromResult(_events.FirstOrDefault(e => e.Slug == slug)!);

        public Task AddEventAsync(CommunityEvent evt) => Task.CompletedTask;
        public Task UpdateEventAsync(CommunityEvent evt) => Task.CompletedTask;
        public Task AddRegistrationAsync(EventRegistration reg) => Task.CompletedTask;

        public Task<bool> IsUserRegisteredAsync(Guid eventId, Guid userId)
        {
            IsUserRegisteredCalls++;
            return Task.FromResult(false);
        }

        public Task<HashSet<Guid>> GetRegisteredEventIdsAsync(
            Guid userId,
            IReadOnlyCollection<Guid> eventIds,
            CancellationToken cancellationToken = default)
        {
            GetRegisteredEventIdsCalls++;
            if (!_registrationsByUser.TryGetValue(userId, out var set))
            {
                return Task.FromResult(new HashSet<Guid>());
            }

            return Task.FromResult(eventIds.Where(set.Contains).ToHashSet());
        }

        public Task<bool> IsEmailRegisteredAsync(Guid eventId, string email) => Task.FromResult(false);
    }
}
