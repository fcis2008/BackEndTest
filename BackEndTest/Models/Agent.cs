namespace BackEndTest.Models
{
    public class Agent
    {
        public string Name { get; set; } = string.Empty;
        public SeniorityLevel Level { get; set; }
        public bool IsAcceptNewChats { get; set; } = true;
        public int CurrentChats { get; set; } = 0;
        public int MaxConcurrentChats => (int)(10 * Efficiency);

        private double Efficiency => Level switch
        {
            SeniorityLevel.Junior => 0.4,
            SeniorityLevel.MidLevel => 0.6,
            SeniorityLevel.Senior => 0.8,
            SeniorityLevel.TeamLead => 0.5,
            _ => 0.4
        };
    }
}
