namespace TravelMate;

public sealed class ReminderWorker(Store store, IConfiguration config, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = Math.Clamp(config.GetValue("TravelMate:ReminderIntervalSeconds", 60), 1, 3600);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(interval));
        do
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                if (store.Read(s => s.Trips.Any(t => t.DeletedAt is null && t.EndDate >= DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)))))
                    store.Write((state, _) => Generate(state, now));
            }
            catch (Exception error)
            {
                logger.LogError(error, "Reminder processing failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static int Generate(State state, DateTimeOffset now)
    {
        var existing = state.Notifications.Select(n => (n.UserId, n.TripId, n.Key)).ToHashSet();
        var count = 0;
        foreach (var trip in state.Trips.Where(t => t.DeletedAt is null))
        {
            var zone = TripRules.Zone(trip.TimeZone);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            if (today < trip.StartDate.AddDays(-1) || today > trip.EndDate) continue;
            var recipients = trip.Members.Keys.Append(trip.UserId).ToArray();
            if (today == trip.StartDate.AddDays(-1))
                Add($"departure:{trip.StartDate:yyyy-MM-dd}:{trip.TimeZone}",
                    $"Ngày mai khởi hành chuyến {trip.Name} đến {trip.Destination}.");
            foreach (var activity in trip.Activities.Where(a => a.Date == today || a.Date == today.AddDays(1)))
            {
                var local = activity.Date.ToDateTime(activity.Start);
                if (zone.IsInvalidTime(local)) continue;
                var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
                if (now >= start.AddMinutes(-30) && now < start)
                    Add($"activity:{activity.Id}:{start:O}", $"{activity.Title} bắt đầu lúc {activity.Start:HH:mm} ({trip.Name}).");
            }

            void Add(string key, string message)
            {
                foreach (var user in recipients)
                    if (existing.Add((user, trip.Id, key)))
                    {
                        state.Notifications.Add(new(Guid.NewGuid(), trip.Id, user, key, message, now));
                        count++;
                    }
            }
        }
        return count;
    }
}
