using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Checks every minute for quizzes that have closed and publishes their
// graded results, so nobody has to remember to do it.
public sealed class QuizResultsPublisher : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly ILogger<QuizResultsPublisher> _logger;

    public QuizResultsPublisher(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        ILogger<QuizResultsPublisher> logger)
    {
        _contextFactory = contextFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app finish starting (and migrating) first.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

            using var timer = new PeriodicTimer(Interval);

            do
            {
                try
                {
                    var count = await QuizResultsService
                        .PublishClosedQuizzesAsync(
                            _contextFactory,
                            DateTime.UtcNow);

                    if (count > 0)
                    {
                        _logger.LogInformation(
                            "Published {Count} quiz result(s).",
                            count);
                    }
                }
                catch (Exception exception) when (
                    exception is not OperationCanceledException)
                {
                    // One bad run must not stop the worker.
                    _logger.LogError(
                        exception,
                        "Publishing quiz results failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
