class Trip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Owner { get; set; } = "";
    public int Version { get; set; }
    public bool Deleted { get; set; }
    public Dictionary<string, string> Members { get; set; } = new();
    public Dictionary<string, Invitation> Pending { get; set; } = new();
    public required Plan Plan { get; set; }
}
class Plan
{
    public string Title { get; set; } = "";
    public string Destination { get; set; } = "";
    public string Description { get; set; } = "";
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public int Cover { get; set; }
    public List<Activity> Activities { get; set; } = [];
    public List<Place> Places { get; set; } = [];
    public decimal Total { get; set; }
    public decimal[] Limits { get; set; } = [0, 0, 0, 0];
    public List<Expense> Expenses { get; set; } = [];
    public List<Packing> Packing { get; set; } = [];
    // fields
}
record Credentials(string? Email, string? Password, string? RefreshToken);
record Profile(string Name, string Budget, string Food, string Pace);

record Activity(string Id, DateOnly Day, string Name, string Start, string End, string? Note, int OrderIndex);
record Place(string Name, string Address, double Lat, double Lng, string Category);
record Expense(decimal Amount, string Currency, int Category, string? Note, string? ActivityId);
record Packing(string Name, int Category, bool IsChecked);

record Share(string Email, string Role);
record Invitation(string Role, string Digest, long Expiry);
record Redemption(string Token);

record Alert(string Id, string Text);
class Alerts : BackgroundService
{
    public Func<List<Alert>>? Generate { get; set; }

    public volatile List<Alert> Items = [];
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Items = Generate!();
            await Task.Delay(TimeSpan.FromSeconds(10), token);
        }
    }
}
