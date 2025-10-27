namespace BackEndTest.Models
{
    public class Team
    {
        public string Name { get; set; } = string.Empty;
        public List<Agent> Agents { get; set; } = [];
        public double Capacity => Math.Floor(Agents.Sum(a => (double)a.MaxConcurrentChats));
        public double MaxQueueSize => Capacity * 1.5;
    }
}
