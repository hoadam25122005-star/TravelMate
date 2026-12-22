namespace TravelMate;

public sealed record Preferences(decimal Budget = 0, string Cuisine = "", string Pace = "balanced");
public sealed record Account(Guid Id, string Email, string PasswordHash, string Name, Preferences Preferences);
public sealed record ProfileUpdate(string? Name, Preferences? Preferences);
public sealed record Credentials(string? Email, string? Password, string? Name);
public sealed record Session(Guid Id, Guid UserId, string RefreshHash, DateTimeOffset Expires);
public sealed record RefreshInput(string? RefreshToken);
public sealed record TripInput(string? Name, string? Destination, DateOnly StartDate, DateOnly EndDate,
    string? Description, string? TimeZone = "Asia/Ho_Chi_Minh");
public sealed class Trip
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public required string Name { get; set; }
    public required string Destination { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Description { get; set; } = "";
    public string TimeZone { get; set; } = "Asia/Ho_Chi_Minh";
    public DateTimeOffset? DeletedAt { get; set; }
    public List<Activity> Activities { get; set; } = [];
    public List<string> PlaceIds { get; set; } = [];
    public Budget Budget { get; set; } = new("VND", 0, []);
    public List<Expense> Expenses { get; set; } = [];
    public List<ChecklistItem> Checklist { get; set; } = [];
    public Dictionary<Guid, string> Members { get; set; } = [];
    public List<TripDocument> Documents { get; set; } = [];
    public List<Invitation> Invitations { get; set; } = [];
}

public sealed record ActivityInput(DateOnly Date, TimeOnly Start, TimeOnly End, string? Title,
    string? Notes, string? PlaceId);
public sealed record Activity(Guid Id, DateOnly Date, TimeOnly Start, TimeOnly End, string Title,
    string Notes, string? PlaceId, int OrderIndex);
public sealed record ReorderInput(DateOnly Date, Guid[]? Ids);
public sealed record Conflict(DateOnly Date, Guid FirstId, Guid SecondId);
public sealed record Place(string Id, string City, string Name, string Category, string Address,
    double Latitude, double Longitude);
public sealed record Budget(string Currency, decimal Total, Dictionary<string, decimal> Allocations);
public sealed record ExpenseInput(decimal Amount, string? Currency, string? Category, string? Notes,
    Guid? ActivityId, Guid? ReceiptId, DateOnly Date);
public sealed record Expense(Guid Id, decimal Amount, string Currency, decimal VndAmount, string Category,
    string Notes, Guid? ActivityId, Guid? ReceiptId, DateOnly Date);
public sealed record ChecklistInput(string? Title, string? Group, bool IsChecked);
public sealed record ChecklistItem(Guid Id, string Title, string Group, bool IsChecked);
public sealed record TripDocument(Guid Id, string Name, string ContentType, int Size);
public sealed record Invitation(Guid Id, string Hash, string? Email, string Role, DateTimeOffset Expires);
public sealed record InviteInput(string? Email, string? Role);
public sealed record InviteAcceptance(string? Token);
public sealed record Notification(Guid Id, Guid TripId, Guid UserId, string Key, string Message,
    DateTimeOffset Created, bool IsRead = false);
public sealed record AuditEntry(DateTimeOffset Created, Guid? UserId, string Action, Guid? TripId);

public sealed class State
{
    public List<Account> Accounts { get; set; } = [];
    public List<Session> Sessions { get; set; } = [];
    public List<Trip> Trips { get; set; } = [];
    public List<Notification> Notifications { get; set; } = [];
}

public sealed class ApiError(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
