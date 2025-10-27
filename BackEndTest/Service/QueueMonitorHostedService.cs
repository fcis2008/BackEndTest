namespace BackEndTest.Service
{
    public class QueueMonitorHostedService : BackgroundService
    {
        private readonly ChatQueueService _queueService;
        private readonly ILogger<QueueMonitorHostedService> _logger;
        private readonly TimeSpan _monitorInterval = TimeSpan.FromSeconds(1); // run every 1s (per spec)

        public QueueMonitorHostedService(ChatQueueService queueService, ILogger<QueueMonitorHostedService> logger)
        {
            _queueService = queueService ?? throw new ArgumentNullException(nameof(queueService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("QueueMonitorHostedService started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _queueService.MonitorPollsAndCleanup();
                    _queueService.TryAssignQueuedChats();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while monitoring queue");
                }

                await Task.Delay(_monitorInterval, stoppingToken);
            }

            _logger.LogInformation("QueueMonitorHostedService stopping.");
        }
    }
}
