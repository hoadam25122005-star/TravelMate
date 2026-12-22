namespace TravelMate;

public static class TravelFeatures
{
    public static void MapTravelFeatures(this RouteGroupBuilder api)
    {
        var trips = api.MapGroup("/trips/{id:guid}");
        trips.MapGet("/suggestions", (Guid id, Store store, HttpContext http, int? days) =>
        {
            var uid = Auth.User(http);
            return store.Read(state =>
            {
                var trip = TripRules.Find(state, id, uid);
                var available = trip.EndDate.DayNumber - trip.StartDate.DayNumber + 1;
                if (days.HasValue && (days.Value < 1 || days.Value > available))
                    throw new ApiError(400, "Số ngày gợi ý phải nằm trong thời lượng chuyến đi.");
                return Catalog.Suggest(trip, state.Accounts.Single(u => u.Id == uid).Preferences, days ?? available);
            });
        });
        trips.MapPost("/suggestions/apply", (Guid id, ActivityInput[] inputs, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "suggestions.apply", (trip, _) =>
            {
                if (inputs.Length is < 1 or > 360 || inputs.Any(i => i is null))
                    throw new ApiError(400, "Chọn từ 1 đến 360 hoạt động hợp lệ.");
                var added = new List<Activity>();
                foreach (var input in inputs)
                {
                    var duplicate = trip.Activities.Any(a => a.Date == input.Date && a.Start == input.Start &&
                        a.End == input.End && a.Title == input.Title?.Trim() && a.Notes == (input.Notes?.Trim() ?? "") &&
                        a.PlaceId == (string.IsNullOrWhiteSpace(input.PlaceId) ? null : input.PlaceId));
                    if (duplicate) continue;
                    var activity = TripRules.BuildActivity(trip, input);
                    trip.Activities.Add(activity);
                    added.Add(activity);
                }
                return new { Activities = added, Conflicts = TripRules.Conflicts(trip) };
            }));
        trips.MapPut("/places/{placeId}", (Guid id, string placeId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "place.save", (trip, _) =>
            {
                var place = Catalog.Get(placeId);
                if (!trip.PlaceIds.Contains(place.Id)) trip.PlaceIds.Add(place.Id);
                return place;
            }));
        trips.MapDelete("/places/{placeId}", (Guid id, string placeId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "place.remove", (trip, _) =>
            {
                trip.PlaceIds.Remove(placeId);
                return Results.NoContent();
            }));
        trips.MapGet("/budget", (Guid id, Store store, HttpContext http) =>
            TripRules.Read(store, http, id, t => new { t.Budget, t.Expenses, Dashboard = TripRules.Dashboard(t) }));
        trips.MapPut("/budget", (Guid id, Budget input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "budget.update", (trip, _) =>
            {
                var currency = Currency(input.Currency);
                if (input.Total is < 0 or > 1_000_000_000_000 || input.Allocations is null ||
                    input.Allocations.Any(a => !TripRules.Categories.Contains(a.Key) || a.Value < 0 || a.Value > input.Total) ||
                    input.Allocations.Values.Sum() > input.Total)
                    throw new ApiError(400, "Phân bổ phải là số không âm và không vượt ngân sách tổng.");
                trip.Budget = new(currency, input.Total, input.Allocations);
                return TripRules.Dashboard(trip);
            }));
        trips.MapPost("/expenses", (Guid id, ExpenseInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "expense.create", (trip, _) => SaveExpense(trip, input, null)));
        trips.MapPut("/expenses/{expenseId:guid}", (Guid id, Guid expenseId, ExpenseInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "expense.update", (trip, _) => SaveExpense(trip, input, expenseId)));
        trips.MapDelete("/expenses/{expenseId:guid}", (Guid id, Guid expenseId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "expense.delete", (trip, _) =>
            {
                if (trip.Expenses.RemoveAll(e => e.Id == expenseId) == 0)
                    throw new ApiError(404, "Không tìm thấy chi tiêu.");
                return Results.NoContent();
            }));
        trips.MapGet("/checklist", (Guid id, string? group, bool? isChecked, Store store, HttpContext http) =>
            TripRules.Read(store, http, id, trip => trip.Checklist.Where(c =>
                (group is null || c.Group == group) && (!isChecked.HasValue || c.IsChecked == isChecked)).ToArray()));
        trips.MapPost("/checklist", (Guid id, ChecklistInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "checklist.create", (trip, _) => SaveChecklist(trip, input, null)));
        trips.MapPut("/checklist/{itemId:guid}", (Guid id, Guid itemId, ChecklistInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "checklist.update", (trip, _) => SaveChecklist(trip, input, itemId)));
        trips.MapDelete("/checklist/{itemId:guid}", (Guid id, Guid itemId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "checklist.delete", (trip, _) =>
            {
                if (trip.Checklist.RemoveAll(c => c.Id == itemId) == 0)
                    throw new ApiError(404, "Không tìm thấy vật dụng.");
                return Results.NoContent();
            }));
        MapCollaboration(api, trips);
        MapNotifications(api);
    }

    private static string Currency(string? input)
    {
        var currency = input?.Trim().ToUpperInvariant();
        return currency is not null && TripRules.Rates.ContainsKey(currency)
            ? currency : throw new ApiError(400, "Loại tiền chưa được hỗ trợ.");
    }

    private static Expense SaveExpense(Trip trip, ExpenseInput input, Guid? id)
    {
        if (input.Amount is <= 0 or > 1_000_000_000_000 || input.Date == default ||
            input.Category is null || !TripRules.Categories.Contains(input.Category))
            throw new ApiError(400, "Số tiền, ngày hoặc hạng mục chi tiêu không hợp lệ.");
        if (input.ActivityId is { } activity && trip.Activities.All(a => a.Id != activity))
            throw new ApiError(400, "Hoạt động không thuộc chuyến đi.");
        if (input.ReceiptId is { } document && trip.Documents.All(d => d.Id != document))
            throw new ApiError(400, "Hóa đơn không thuộc chuyến đi.");
        var currency = Currency(input.Currency);
        var expense = new Expense(id ?? Guid.NewGuid(), input.Amount, currency, input.Amount * TripRules.Rates[currency],
            input.Category, TripRules.Optional(input.Notes, 1000, "Ghi chú"), input.ActivityId, input.ReceiptId, input.Date);
        if (id is null) trip.Expenses.Add(expense);
        else
        {
            var index = trip.Expenses.FindIndex(e => e.Id == id);
            if (index < 0) throw new ApiError(404, "Không tìm thấy chi tiêu.");
            trip.Expenses[index] = expense;
        }
        return expense;
    }

    private static ChecklistItem SaveChecklist(Trip trip, ChecklistInput input, Guid? id)
    {
        var group = input.Group is { } category && TripRules.ChecklistGroups.Contains(category) ? category :
            throw new ApiError(400, "Nhóm hành lý không hợp lệ.");
        var item = new ChecklistItem(id ?? Guid.NewGuid(), TripRules.Required(input.Title, 120, "Vật dụng"), group, input.IsChecked);
        if (id is null) trip.Checklist.Add(item);
        else
        {
            var index = trip.Checklist.FindIndex(c => c.Id == id);
            if (index < 0) throw new ApiError(404, "Không tìm thấy vật dụng.");
            trip.Checklist[index] = item;
        }
        return item;
    }

    private static void MapCollaboration(RouteGroupBuilder api, RouteGroupBuilder trips)
    {
        trips.MapGet("/collaboration", (Guid id, Store store, HttpContext http) => store.Read(state =>
        {
            var trip = TripRules.Find(state, id, Auth.User(http), "Owner");
            return new
            {
                Members = trip.Members.Select(m =>
                {
                    var account = state.Accounts.Single(a => a.Id == m.Key);
                    return new { account.Id, account.Name, account.Email, Role = m.Value };
                }).ToArray(),
                Invitations = trip.Invitations.Where(i => i.Expires > DateTimeOffset.UtcNow)
                    .Select(i => new { i.Id, i.Email, i.Role, i.Expires }).ToArray()
            };
        }));
        trips.MapPost("/invitations", (Guid id, InviteInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "invitation.create", (trip, _) =>
            {
                var role = input.Role is "Viewer" or "Editor" ? input.Role :
                    throw new ApiError(400, "Chọn quyền Viewer hoặc Editor.");
                var email = string.IsNullOrWhiteSpace(input.Email) ? null : Auth.Email(input.Email);
                var token = Auth.Token();
                var invitation = new Invitation(Guid.NewGuid(), Auth.Hash(token), email, role, DateTimeOffset.UtcNow.AddDays(7));
                trip.Invitations.RemoveAll(i => i.Expires <= DateTimeOffset.UtcNow);
                trip.Invitations.Add(invitation);
                return new { invitation.Id, invitation.Email, invitation.Role, invitation.Expires, Token = token };
            }, "Owner"));
        trips.MapDelete("/invitations/{invitationId:guid}", (Guid id, Guid invitationId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "invitation.revoke", (trip, _) =>
            {
                if (trip.Invitations.RemoveAll(i => i.Id == invitationId) == 0)
                    throw new ApiError(404, "Không tìm thấy lời mời.");
                return Results.NoContent();
            }, "Owner"));
        trips.MapPut("/members/{memberId:guid}", (Guid id, Guid memberId, InviteInput input, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "member.update", (trip, _) =>
            {
                if (!trip.Members.ContainsKey(memberId)) throw new ApiError(404, "Không tìm thấy thành viên.");
                trip.Members[memberId] = input.Role is "Viewer" or "Editor" ? input.Role :
                    throw new ApiError(400, "Chọn quyền Viewer hoặc Editor.");
                return Results.NoContent();
            }, "Owner"));
        trips.MapDelete("/members/{memberId:guid}", (Guid id, Guid memberId, Store store, HttpContext http) =>
            TripRules.Write(store, http, id, "member.remove", (trip, _) =>
            {
                if (!trip.Members.Remove(memberId)) throw new ApiError(404, "Không tìm thấy thành viên.");
                return Results.NoContent();
            }, "Owner"));
        api.MapPost("/invitations/accept", (InviteAcceptance input, Store store, HttpContext http) =>
        {
            var uid = Auth.User(http);
            if (input.Token is not { Length: 43 }) throw new ApiError(404, "Lời mời không hợp lệ.");
            var hash = Auth.Hash(input.Token);
            return store.Write((state, tx) =>
            {
                var trip = state.Trips.Find(t => t.DeletedAt is null && t.Invitations.Any(i => i.Hash == hash));
                var invite = trip?.Invitations.Find(i => i.Hash == hash);
                if (trip is null || invite is null || invite.Expires <= DateTimeOffset.UtcNow)
                    throw new ApiError(404, "Lời mời đã hết hạn hoặc đã được sử dụng.");
                if (trip.UserId == uid)
                    throw new ApiError(409, "Bạn đã là chủ chuyến đi.");
                var account = state.Accounts.Single(a => a.Id == uid);
                if (invite.Email is not null && invite.Email != account.Email)
                    throw new ApiError(403, "Lời mời dành cho một địa chỉ email khác.");
                if (!trip.Members.TryGetValue(uid, out var role) || role == "Viewer")
                    trip.Members[uid] = invite.Role;
                trip.Invitations.Remove(invite);
                tx.TripId = trip.Id;
                return TripRules.Summary(trip, uid);
            }, "invitation.accept", uid);
        });
    }

    private static void MapNotifications(RouteGroupBuilder api)
    {
        api.MapGet("/notifications", (Store store, HttpContext http) =>
        {
            var uid = Auth.User(http);
            return store.Read(state => state.Notifications.Where(n => n.UserId == uid &&
                state.Trips.Any(t => t.Id == n.TripId && t.DeletedAt is null && TripRules.Role(t, uid) is not null))
                .OrderByDescending(n => n.Created).Take(100)
                .Select(n => new { n.Id, n.TripId, n.Message, n.Created, n.IsRead }).ToArray());
        });
        api.MapPut("/notifications/{notificationId:guid}/read", (Guid notificationId, Store store, HttpContext http) =>
        {
            var uid = Auth.User(http);
            return store.Write((state, _) =>
            {
                var index = state.Notifications.FindIndex(n => n.Id == notificationId && n.UserId == uid &&
                    state.Trips.Any(t => t.Id == n.TripId && t.DeletedAt is null && TripRules.Role(t, uid) is not null));
                if (index < 0) throw new ApiError(404, "Không tìm thấy thông báo.");
                state.Notifications[index] = state.Notifications[index] with { IsRead = true };
                return Results.NoContent();
            });
        });
    }
}
