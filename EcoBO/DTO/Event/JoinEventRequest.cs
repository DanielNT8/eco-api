namespace EcoBO.DTO.Event
{
    public class JoinEventRequest
    {
        public string ParticipantName { get; set; } = string.Empty;

        public string ParticipantEmail { get; set; } = string.Empty;

        public string? ParticipantPhone { get; set; }
    }
}
