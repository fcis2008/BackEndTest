namespace BackEndTest.Models
{
    public class ChatSession
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime LastPollAt { get; set; } = DateTime.UtcNow;
        public bool IsActive { get; set; } = true;
        public string? AssignedAgent { get; set; } = null;
    }
}
