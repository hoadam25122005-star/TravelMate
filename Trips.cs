using System.Globalization;
using System.Text;

namespace TravelMate;

public static class TripRules
{
    public static readonly string[] Categories = ["food", "transport", "lodging", "tickets", "other"];
    public static readonly string[] ChecklistGroups = ["documents", "clothes", "devices", "other"];
    public static readonly Dictionary<string, decimal> Rates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VND"] = 1, ["USD"] = 25000, ["EUR"] = 27000, ["JPY"] = 165,
        ["THB"] = 730, ["SGD"] = 18500, ["KRW"] = 18
    };

    public static string Required(string? input, int max, string field)
    {
        var value = Optional(input, max, field);
        return value.Length > 0 ? value : throw new ApiError(400, $"Vui lòng nhập {field.ToLowerInvariant()}.");
    }

    public static string Optional(string? input, int max, string field)
    {
        var value = input?.Trim() ?? "";
        if (value.Length > max || value.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new ApiError(400, $"{field} không hợp lệ hoặc dài quá {max} ký tự.");
        return value;
    }

    public static TimeZoneInfo Zone(string? id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id ?? "Asia/Ho_Chi_Minh"); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        { throw new ApiError(400, "Múi giờ không hợp lệ."); }
    }

    public static string? Role(Trip trip, Guid uid) => trip.UserId == uid ? "Owner" : trip.Members.GetValueOrDefault(uid);

    public static Trip Find(State state, Guid id, Guid uid, string access = "Viewer")
    {
        var trip = state.Trips.Find(item => item.Id == id && item.DeletedAt is null);
        if (trip is null || Role(trip, uid) is not { } role)
            throw new ApiError(404, "Không tìm thấy chuyến đi.");
        if ((access == "Owner" && role != "Owner") || (access == "Editor" && role == "Viewer"))
            throw new ApiError(403, "Bạn không có quyền thực hiện thao tác này.");
        return trip;
    }

    public static T Read<T>(Store store, HttpContext http, Guid id, Func<Trip, T> read) =>
        store.Read(state => read(Find(state, id, Auth.User(http))));

    public static T Write<T>(Store store, HttpContext http, Guid id, string action,
        Func<Trip, Store.Transaction, T> update, string access = "Editor")
    {
        var user = Auth.User(http);
        return store.Write((state, tx) =>
        {
            tx.TripId = id;
            return update(Find(state, id, user, access), tx);
        }, action, user);
    }

    public static string Status(Trip trip)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone(trip.TimeZone)).DateTime);
        if (today > trip.EndDate) return "Completed";
        return today < trip.StartDate ? "Upcoming" : "Ongoing";
    }

    public static object Summary(Trip trip, Guid uid) => new
    {
        trip.Id, trip.Name, trip.Destination, trip.StartDate, trip.EndDate, trip.Description,
        trip.TimeZone, Role = Role(trip, uid), Status = Status(trip), ActivityCount = trip.Activities.Count
    };

    public static object Detail(Trip trip, Guid uid) => new
    {
        trip.Id, trip.Name, trip.Destination, trip.StartDate, trip.EndDate, trip.Description,
        trip.TimeZone, Role = Role(trip, uid), Status = Status(trip),
        Activities = trip.Activities.OrderBy(a => a.Date).ThenBy(a => a.OrderIndex).ToArray(),
        Conflicts = Conflicts(trip), Places = trip.PlaceIds.Select(Catalog.Get).ToArray(),
        trip.Budget, Dashboard = Dashboard(trip), trip.Expenses, trip.Checklist, trip.Documents
    };

    public static void Update(Trip trip, TripInput input)
    {
        if (input.StartDate < new DateOnly(1900, 1, 1) || input.EndDate < input.StartDate ||
            input.EndDate.DayNumber - input.StartDate.DayNumber >= 90 || input.EndDate.Year > 9998)
            throw new ApiError(400, "Ngày kết thúc phải từ ngày bắt đầu và chuyến đi dài tối đa 90 ngày.");
        if (trip.Activities.Any(a => a.Date < input.StartDate || a.Date > input.EndDate))
            throw new ApiError(409, "Hãy dời các hoạt động nằm ngoài khoảng ngày mới trước khi lưu.");
        var timeZone = Zone(input.TimeZone);
        if (trip.Activities.Any(a => timeZone.IsInvalidTime(a.Date.ToDateTime(a.Start)) ||
            timeZone.IsInvalidTime(a.Date.ToDateTime(a.End))))
            throw new ApiError(409, "Múi giờ mới có hoạt động rơi vào giờ địa phương không tồn tại.");
        trip.Name = Required(input.Name, 120, "Tên chuyến đi");
        trip.Destination = Required(input.Destination, 120, "Điểm đến");
        trip.Description = Optional(input.Description, 2000, "Mô tả");
        trip.TimeZone = timeZone.Id;
        trip.StartDate = input.StartDate;
        trip.EndDate = input.EndDate;
    }

    public static Activity BuildActivity(Trip trip, ActivityInput input, Guid? id = null)
    {
        if (input.Date < trip.StartDate || input.Date > trip.EndDate)
            throw new ApiError(400, "Ngày hoạt động phải nằm trong chuyến đi.");
        if (input.End <= input.Start)
            throw new ApiError(400, "Giờ kết thúc phải sau giờ bắt đầu trong cùng ngày.");
        var zone = Zone(trip.TimeZone);
        if (zone.IsInvalidTime(input.Date.ToDateTime(input.Start)) || zone.IsInvalidTime(input.Date.ToDateTime(input.End)))
            throw new ApiError(400, "Giờ địa phương không tồn tại trong múi giờ của chuyến đi.");
        var placeId = string.IsNullOrWhiteSpace(input.PlaceId) ? null : Catalog.Get(input.PlaceId).Id;
        var previous = id.HasValue ? trip.Activities.Find(a => a.Id == id) ??
            throw new ApiError(404, "Không tìm thấy hoạt động.") : null;
        var order = previous?.Date == input.Date ? previous.OrderIndex : trip.Activities.Count(a => a.Date == input.Date);
        return new(id ?? Guid.NewGuid(), input.Date, input.Start, input.End,
            Required(input.Title, 140, "Tên hoạt động"), Optional(input.Notes, 1000, "Ghi chú"), placeId, order);
    }

    public static void Reindex(Trip trip, DateOnly date)
    {
        var ordered = trip.Activities.Where(a => a.Date == date).OrderBy(a => a.OrderIndex).ToArray();
        for (var i = 0; i < ordered.Length; i++)
            SetOrder(trip, ordered[i].Id, i);
    }

    public static void SetOrder(Trip trip, Guid id, int order)
    {
        var index = trip.Activities.FindIndex(a => a.Id == id);
        trip.Activities[index] = trip.Activities[index] with { OrderIndex = order };
    }

    public static List<Conflict> Conflicts(Trip trip)
    {
        var result = new List<Conflict>();
        foreach (var group in trip.Activities.GroupBy(a => a.Date))
        {
            var ordered = group.OrderBy(a => a.Start).ThenBy(a => a.Id).ToArray();
            for (var i = 0; i < ordered.Length; i++)
                for (var j = i + 1; j < ordered.Length && ordered[j].Start < ordered[i].End; j++)
                    result.Add(new(group.Key, ordered[i].Id, ordered[j].Id));
        }
        return result;
    }

    public static decimal Converted(Expense expense, string currency) =>
        Math.Round(expense.VndAmount / Rates[currency], currency is "VND" or "JPY" or "KRW" ? 0 : 2);

    public static string BudgetStatus(decimal spent, decimal total)
    {
        if (total == 0) return "unset";
        if (spent > total) return "over";
        if (spent == total) return "limit";
        return spent >= total * .8m ? "warning" : "ok";
    }

    public static object Dashboard(Trip trip)
    {
        var budget = trip.Budget;
        var spent = trip.Expenses.Sum(e => Converted(e, budget.Currency));
        var categories = Categories.Select(category =>
        {
            var used = trip.Expenses.Where(e => e.Category == category).Sum(e => Converted(e, budget.Currency));
            var allocated = budget.Allocations.GetValueOrDefault(category);
            return new { Category = category, spent = used, allocated, remaining = allocated - used,
                status = BudgetStatus(used, allocated) };
        }).ToArray();
        return new { budget.Currency, budget.Total, spent, remaining = budget.Total - spent,
            status = BudgetStatus(spent, budget.Total), categories };
    }

    public static string Searchable(string text) => string.Concat(text.ToLowerInvariant().Replace('đ', 'd')
        .Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
}

public static class TripEndpoints
{
    public static void MapTrips(this RouteGroupBuilder api)
    {
        api.MapGet("/trips", (Store store, HttpContext http, string? status, int page = 1, int pageSize = 12) =>
        {
            if (status is not (null or "" or "Upcoming" or "Ongoing" or "Completed"))
                throw new ApiError(400, "Bộ lọc trạng thái không hợp lệ.");
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 100);
            var uid = Auth.User(http);
            return store.Read(state =>
            {
                var trips = state.Trips.Where(t => t.DeletedAt is null && TripRules.Role(t, uid) is not null &&
                    (string.IsNullOrEmpty(status) || TripRules.Status(t) == status))
                    .OrderByDescending(t => t.StartDate).ThenBy(t => t.Id).ToArray();
                var skip = (long)(page - 1) * pageSize;
                var items = skip >= trips.Length ? [] : trips.Skip((int)skip).Take(pageSize).Select(t => TripRules.Summary(t, uid)).ToArray();
                return new { Items = items, Total = trips.Length, Page = page, PageSize = pageSize };
            });
        });
        api.MapPost("/trips", (TripInput input, Store store, HttpContext http) =>
        {
            var uid = Auth.User(http);
            var trip = new Trip { UserId = uid, Name = "", Destination = "" };
            TripRules.Update(trip, input);
            return store.Write((state, tx) =>
            {
                state.Trips.Add(trip);
                tx.TripId = trip.Id;
                return Results.Created($"/api/trips/{trip.Id}", TripRules.Detail(trip, uid));
            }, "trip.create", uid);
        });
        api.MapPost("/trips/demo", (Store store, HttpContext http) =>
        {
            var uid = Auth.User(http);
            var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7));
            var trip = new Trip { UserId = uid, Name = "Cuối tuần ở Đà Nẵng", Destination = "Đà Nẵng",
                StartDate = date, EndDate = date.AddDays(2), Description = "Khám phá bãi biển, dạo sông Hàn và thử món địa phương." };
            trip.PlaceIds.AddRange(["dad-1", "dad-2", "dad-3"]);
            trip.Budget = new("VND", 4_000_000, new() { ["food"] = 900_000, ["lodging"] = 1_500_000,
                ["transport"] = 1_100_000, ["tickets"] = 500_000 });
            trip.Checklist.AddRange([new(Guid.NewGuid(), "Giấy tờ tùy thân", "documents", false),
                new(Guid.NewGuid(), "Áo khoác nhẹ", "clothes", false), new(Guid.NewGuid(), "Pin dự phòng", "devices", false)]);
            foreach (var item in Catalog.Suggest(trip, new(0, "", "relaxed"), 3))
                trip.Activities.Add(TripRules.BuildActivity(trip, item));
            return store.Write((state, tx) =>
            {
                state.Trips.Add(trip);
                tx.TripId = trip.Id;
                return Results.Created($"/api/trips/{trip.Id}", TripRules.Detail(trip, uid));
            }, "trip.demo", uid);
        });
        var trips = api.MapGroup("/trips/{id:guid}");
        trips.MapGet("", (Guid id, Store store, HttpContext http) =>
            TripRules.Read(store, http, id, t => TripRules.Detail(t, Auth.User(http))));
        trips.MapPut("", (Guid id, TripInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "trip.update", (trip, _) =>
            {
                TripRules.Update(trip, input);
                return TripRules.Detail(trip, Auth.User(http));
            }));
        trips.MapDelete("", (Guid id, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "trip.delete", (trip, _) =>
            {
                trip.DeletedAt = DateTimeOffset.UtcNow;
                return Results.NoContent();
            }, "Owner"));
        trips.MapGet("/activities/conflicts", (Guid id, Store store, HttpContext http) =>
            TripRules.Read(store, http, id, TripRules.Conflicts));
        trips.MapPost("/activities", (Guid id, ActivityInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "activity.create", (trip, _) =>
            {
                var item = TripRules.BuildActivity(trip, input);
                trip.Activities.Add(item);
                return Results.Created($"/api/trips/{id}", new { Activity = item, Conflicts = TripRules.Conflicts(trip) });
            }));
        trips.MapPut("/activities/{activityId:guid}", (Guid id, Guid activityId, ActivityInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "activity.update", (trip, _) =>
            {
                var item = TripRules.BuildActivity(trip, input, activityId);
                var index = trip.Activities.FindIndex(a => a.Id == activityId);
                var oldDate = trip.Activities[index].Date;
                trip.Activities[index] = item;
                if (oldDate != item.Date) TripRules.Reindex(trip, oldDate);
                return new { Activity = item, Conflicts = TripRules.Conflicts(trip) };
            }));
        trips.MapDelete("/activities/{activityId:guid}", (Guid id, Guid activityId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "activity.delete", (trip, _) =>
            {
                var activity = trip.Activities.Find(a => a.Id == activityId) ?? throw new ApiError(404, "Không tìm thấy hoạt động.");
                trip.Activities.Remove(activity);
                TripRules.Reindex(trip, activity.Date);
                for (var i = 0; i < trip.Expenses.Count; i++)
                    if (trip.Expenses[i].ActivityId == activityId)
                        trip.Expenses[i] = trip.Expenses[i] with { ActivityId = null };
                return Results.NoContent();
            }));
        trips.MapPut("/activities/order", (Guid id, ReorderInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "activity.reorder", (trip, _) =>
            {
                var expected = trip.Activities.Where(a => a.Date == input.Date).Select(a => a.Id).ToHashSet();
                if (input.Date < trip.StartDate || input.Date > trip.EndDate || input.Ids is null ||
                    input.Ids.Length != expected.Count || !expected.SetEquals(input.Ids))
                    throw new ApiError(409, "Danh sách thứ tự phải chứa đúng các hoạt động của ngày.");
                for (var i = 0; i < input.Ids.Length; i++) TripRules.SetOrder(trip, input.Ids[i], i);
                return Results.NoContent();
            }));
    }
}
