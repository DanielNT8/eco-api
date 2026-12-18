namespace EcoBO.DTO.Event
{
    public class CreateEventRequest
    {
        public string Title { get; set; } = string.Empty;

        public string? ThumbnailUrl { get; set; }
        public string? Description { get; set; }

        public string Location { get; set; } = string.Empty;

        public DateTime StartDate { get; set; }

        public DateTime EndDate { get; set; }

        public int? MaxParticipants { get; set; }
    }
}
