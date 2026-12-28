using System.Globalization;

namespace DemandPlanner;

/// <summary>A weekly time such as "Sunday 02:00", in this computer's time zone.</summary>
public record WeeklyTime(DayOfWeek Day, TimeOnly Time)
{
    public static WeeklyTime Parse(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && Enum.TryParse<DayOfWeek>(parts[0], ignoreCase: true, out var day) && !int.TryParse(parts[0], out _)
            && TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return new WeeklyTime(day, time);
        throw new InvalidOperationException($"\"{text}\" is not a weekly time. Write it like \"Sunday 02:00\".");
    }

    /// <summary>The latest moment, at or before now, when the job should have run.</summary>
    public DateTime LastDue(DateTime now)
    {
        var due = now.Date.AddDays(-(((int)now.DayOfWeek - (int)Day + 7) % 7)).Add(Time.ToTimeSpan());
        return due <= now ? due : due.AddDays(-7);
    }

    public override string ToString() => $"{Day} {Time:HH:mm}";
}

/// <summary>Runs the two jobs, one at a time, and records what happened.</summary>
public class JobRunner(Database db, Forecasts forecasts, IConfiguration config, ILogger<JobRunner> log)
{
    public const string Train = "Train", Forecast = "Forecast";

    private readonly SemaphoreSlim _running = new(1, 1);

    public IReadOnlyDictionary<string, WeeklyTime> Schedule { get; } = new Dictionary<string, WeeklyTime>
    {
        [Train] = WeeklyTime.Parse(config["Jobs:Train"]!),
        [Forecast] = WeeklyTime.Parse(config["Jobs:Forecast"]!)
    };

    /// <summary>Runs a job. A failure is recorded and returned, not thrown.</summary>
    public async Task<JobRun> RunAsync(string job, string startedBy)
    {
        await _running.WaitAsync();
        try
        {
            var startedAt = Database.Now;
            string status, message;
            try
            {
                (status, message) = job == Train ? await TrainAsync() : await ForecastAsync();
            }
            catch (Exception x)
            {
                log.LogError(x, "The {Job} job failed", job);
                (status, message) = ("Failed", x is UserException or ForecastUnavailableException
                    ? x.Message : "Something went wrong. See the API's terminal for details.");
            }
            var run = new JobRun(job, startedBy, startedAt, Database.Now, status, message);
            await db.AddJobRunAsync(run);
            log.LogInformation("{Job} job: {Status}. {Message}", job, status, message);
            return run;
        }
        finally { _running.Release(); }
    }

    private async Task<(string, string)> TrainAsync()
    {
        var result = await forecasts.TrainAsync();
        var status = result.Status switch { "trained" => "Done", "skipped" => "Skipped", _ => "Rejected" };
        return (status, result.Message);
    }

    /// <summary>Forecasts with the saved model and stores the result, so planning never waits for the model.</summary>
    private async Task<(string, string)> ForecastAsync()
    {
        var forecast = await forecasts.ForecastAsync();
        await db.SaveForecastAsync(forecast);
        return ("Done", $"Week of {forecast.Week}, {forecast.Products.Count} products, using {forecast.ModelVersion}");
    }
}

/// <summary>Checks regularly whether a job is due. If the computer was off at the time, the job runs when it is back.</summary>
public class JobScheduler(JobRunner jobs, Database db, Forecasts forecasts, ILogger<JobScheduler> log) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    private bool _waiting;

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        do
        {
            try { await CheckAsync(); }
            catch (Exception x) { log.LogError(x, "Could not check the scheduled jobs"); }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }

    private async Task CheckAsync()
    {
        string? modelVersion;
        try { modelVersion = await forecasts.ModelVersionAsync(); }
        catch (ForecastUnavailableException)
        {
            if (!_waiting) log.LogWarning("Waiting for the forecasting service. Start it with: python service.py");
            _waiting = true;
            return;
        }
        _waiting = false;

        // Training goes first, so the forecast uses the newest model.
        if (await IsDueAsync(JobRunner.Train))
        {
            await jobs.RunAsync(JobRunner.Train, "Schedule");
            modelVersion = await forecasts.ModelVersionAsync();
        }
        if (modelVersion is null) return; // nothing to forecast with yet

        // A new model, or a return to an old one, also means a new forecast.
        var changed = (await db.LatestForecastAsync())?.ModelVersion != modelVersion;
        if (await IsDueAsync(JobRunner.Forecast, changed)) await jobs.RunAsync(JobRunner.Forecast, "Schedule");
    }

    private async Task<bool> IsDueAsync(string job, bool changed = false)
    {
        var last = await db.LastJobRunAsync(job);
        if (last is null) return true;
        var started = DateTime.Parse(last.StartedAt, null, System.Globalization.DateTimeStyles.RoundtripKind);
        if (last.Status == "Failed") return DateTime.UtcNow - started > RetryAfter;
        return changed || started < jobs.Schedule[job].LastDue(DateTime.Now).ToUniversalTime();
    }
}
