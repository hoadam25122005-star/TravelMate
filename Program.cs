using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders().AddJsonConsole();
var directory = Environment.GetEnvironmentVariable("TRAVEL_DATA") ?? "data";
Directory.CreateDirectory(directory);
var keyFile = Path.Combine(directory, "key");
if (!File.Exists(keyFile)) File.WriteAllBytes(keyFile, RandomNumberGenerator.GetBytes(64));
var key = new SymmetricSecurityKey(File.ReadAllBytes(keyFile));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new() { ValidIssuer = "travel", ValidAudience = "travel", IssuerSigningKey = key, ClockSkew = TimeSpan.Zero };
});
builder.Services.AddAuthorization();
builder.Services.AddHealthChecks();
var alerts = new Alerts(); builder.Services.AddHostedService(_ => alerts); var app = builder.Build();
app.UseExceptionHandler(a => a.Run(async c =>
{
    c.Response.StatusCode = 500;
    await c.Response.WriteAsJsonAsync(new { error = "Lỗi hệ thống", id = c.TraceIdentifier });
}));
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (InvalidDataException ex) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }); }
    finally { app.Logger.LogInformation("Audit {User} {Method} {Path} {Status}", ctx.User.FindFirst("sub")?.Value, ctx.Request.Method, ctx.Request.Path, ctx.Response.StatusCode); }
});
app.UseAuthorization();
app.MapHealthChecks("/health");
using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "travel.db") }.ToString());
db.Open();
SqliteCommand Cmd(string sql, params object[] values)
{
    var cmd = db.CreateCommand(); cmd.CommandText = sql;
    for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i]);
    return cmd;
}
Cmd("""
CREATE TABLE IF NOT EXISTS users(email TEXT PRIMARY KEY,hash TEXT,profile TEXT);
CREATE TABLE IF NOT EXISTS sessions(token TEXT PRIMARY KEY,email TEXT,expires INTEGER);
CREATE TABLE IF NOT EXISTS trips(id TEXT PRIMARY KEY,json TEXT);
""").ExecuteNonQuery();
string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
IResult Issue(string email)
{
    var refresh = Token();
    Cmd("INSERT INTO sessions VALUES(@p0,@p1,@p2)", Hash(refresh), email, Now() + 2592000).ExecuteNonQuery();
    var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "travel",
        Audience = "travel",
        Claims = new Dictionary<string, object> { { "sub", email } },
        Expires = DateTime.UtcNow.AddMinutes(15),
        SigningCredentials = new(key, SecurityAlgorithms.HmacSha256)
    });
    return Results.Ok(new { email, accessToken = access, refreshToken = refresh });
}
app.MapPost("/auth/{action}", (string action, Credentials c) =>
{
    lock (db)
    {
        if (action is "refresh" or "logout")
        {
            var token = Hash(c.RefreshToken ?? "");
            var id = Cmd("DELETE FROM sessions WHERE token=@p0 AND expires>@p1 RETURNING email", token, Now()).ExecuteScalar() as string;
            return action == "logout" ? Results.Ok() : id == null ? Results.Unauthorized() : Issue(id);
        }
        var email = c.Email?.Trim().ToLowerInvariant() ?? "";
        Check(new EmailAddressAttribute().IsValid(email) && email.Length <= 254 && email.Split('@').Last().Contains('.'), "Email không hợp lệ");
        Check(c.Password?.Length is >= 8 and <= 128, "Mật khẩu cần 8–128 ký tự");
        var hasher = new PasswordHasher<string>();
        var hash = Cmd("SELECT hash FROM users WHERE email=@p0", email).ExecuteScalar() as string;
        if (action == "register")
        {
            Check(hash == null, "Email đã đăng ký");
            Cmd("INSERT INTO users VALUES(@p0,@p1,@p2)", email, hasher.HashPassword(email, c.Password!), JsonSerializer.Serialize(new Profile(email.Split('@')[0], "Vừa phải", "Địa phương", "Cân bằng"))).ExecuteNonQuery();
        }
        else if (action != "login" || hash == null || hasher.VerifyHashedPassword(email, hash, c.Password!) == PasswordVerificationResult.Failed)
            return Results.Unauthorized();
        return Issue(email);
    }
});
void Check(bool ok, string message = "Dữ liệu không hợp lệ") { if (!ok) throw new InvalidDataException(message); }
var api = app.MapGroup("/api").RequireAuthorization();
string User(HttpContext c) => c.User.FindFirst("sub")!.Value;
Profile GetProfile(string email) => JsonSerializer.Deserialize<Profile>((string)Cmd("SELECT profile FROM users WHERE email=@p0", email).ExecuteScalar()!)!;
api.MapGet("/me", (HttpContext c) => { lock (db) return GetProfile(User(c)); });
api.MapPut("/me", (HttpContext c, Profile p) =>
{
    Check(new[] { p.Name, p.Budget, p.Food, p.Pace }.All(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 100));
    lock (db) Cmd("UPDATE users SET profile=@p0 WHERE email=@p1", JsonSerializer.Serialize(p), User(c)).ExecuteNonQuery();
    return p;
});
MapTrips(); app.Run();

void MapTrips()
{
    IEnumerable<Trip> All()
    {
        using var cmd = Cmd("SELECT json FROM trips WHERE json_extract(json,'$.Deleted')=0");
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) yield return JsonSerializer.Deserialize<Trip>(reader.GetString(0))!;
    }
    void Save(Trip t)
    {
        t.Version++;
        Cmd("INSERT OR REPLACE INTO trips VALUES(@p0,@p1)", t.Id, JsonSerializer.Serialize(t)).ExecuteNonQuery();
    }
    string? Role(Trip t, string email) => t.Owner == email ? "owner" : t.Members.GetValueOrDefault(email);
    object View(Trip t, string email, string? invitation = null) => new { t.Id, t.Version, role = Role(t, email), t.Plan, members = t.Owner == email ? t.Members : null, pending = t.Owner == email ? t.Pending.Keys : null, invitation };
    Trip? Find(string id)
    {
        using var cmd = Cmd("SELECT json FROM trips WHERE id=@p0", id);
        if (cmd.ExecuteScalar() is not string json) return null;
        var trip = JsonSerializer.Deserialize<Trip>(json);
        return trip?.Deleted == false ? trip : null;
    }
    api.MapGet("/trips", (HttpContext c, string? status, int page = 1) =>
    {
        lock (db)
        {
            var email = User(c);
            var today = Today();
            var list = All().Where(t => Role(t, email) != null && (status switch
            {
                "completed" => t.Plan.End < today,
                "upcoming" => t.Plan.Start > today,
                "current" => t.Plan.Start <= today && t.Plan.End >= today,
                _ => true
            }))
            .OrderBy(t => t.Plan.End < today).ThenBy(t => t.Plan.Start).ToList();
            return new { total = list.Count, items = list.Skip((Math.Clamp(page, 1, 100000) - 1) * 6).Take(6).Select(t => View(t, email)).ToList() };
        }
    });
    api.MapPost("/trips", (HttpContext c, Plan p) =>
    {
        Validate(p);
        lock (db)
        {
            var t = new Trip { Plan = p, Owner = User(c) };
            Save(t); return View(t, t.Owner);
        }
    });
    api.MapGet("/trips/{id}", (HttpContext c, string id) =>
    {
        lock (db) { var t = Find(id); return t == null || Role(t, User(c)) == null ? Results.NotFound() : Results.Ok(View(t, User(c))); }
    });
    api.MapPut("/trips/{id}/{version:int}", (HttpContext c, string id, int version, Plan p) =>
    {
        lock (db)
        {
            var t = Find(id);
            if (t == null || Role(t, User(c)) is not ("owner" or "editor")) return Results.Forbid();
            if (version != t.Version) return Results.Conflict();
            Validate(p); t.Plan = p; Save(t); return Results.Ok(View(t, User(c)));
        }
    });
    api.MapDelete("/trips/{id}/{version:int}", (HttpContext c, string id, int version) =>
    {
        lock (db)
        {
            var t = Find(id); if (t == null || t.Owner != User(c)) return Results.Forbid();
            if (t.Version != version) return Results.Conflict();
            t.Deleted = true; Save(t); return Results.Ok();
        }
    });
    api.MapPost("/trips/{id}/share", (HttpContext c, string id, Share share) =>
    {
        lock (db)
        {
            var t = Find(id);
            if (t == null || t.Owner != User(c)) return Results.Forbid();
            var email = share.Email?.Trim().ToLowerInvariant() ?? "";
            Check(new EmailAddressAttribute().IsValid(email) && email != t.Owner && share.Role is "viewer" or "editor" or "remove", "Kiểm tra lại email và quyền");
            string? invitation = null;
            t.Pending.Remove(email);
            if (share.Role == "remove") t.Members.Remove(email);
            else if (t.Members.ContainsKey(email)) t.Members[email] = share.Role;
            else
            {
                invitation = Token();
                t.Pending[email] = new(share.Role, Hash(invitation), Now() + 604800);
            }
            Save(t); return Results.Ok(View(t, t.Owner, invitation));
        }
    });
    api.MapPost("/trips/{id}/accept", (HttpContext c, string id, Redemption request) =>
    {
        lock (db)
        {
            var email = User(c);
            var t = Find(id);
            if (t == null || !t.Pending.TryGetValue(email, out var invitation) || invitation.Expiry <= Now() || Hash(request.Token ?? "") != invitation.Digest) return Results.Forbid();
            t.Pending.Remove(email); t.Members[email] = invitation.Role; Save(t);
            return Results.Ok(View(t, email));
        }
    });
    Cmd("CREATE TABLE IF NOT EXISTS docs(id TEXT PRIMARY KEY,trip TEXT,name TEXT,type TEXT,body BLOB)").ExecuteNonQuery();
    api.MapGet("/trips/{id}/docs", (HttpContext c, string id) =>
    {
        lock (db)
        {
            var t = Find(id); if (t == null || Role(t, User(c)) == null) return Results.Forbid();
            using var cmd = Cmd("SELECT id,name,length(body) FROM docs WHERE trip=@p0", id);
            using var reader = cmd.ExecuteReader(); var list = new List<object>();
            while (reader.Read()) list.Add(new { id = reader.GetString(0), name = reader.GetString(1), size = reader.GetInt32(2) });
            return Results.Ok(list);
        }
    });
    api.MapPost("/trips/{id}/docs", async (HttpContext c, string id) =>
    {
        if (!c.Request.HasFormContentType || c.Request.ContentLength is null or > 5300000) return Results.BadRequest();
        var f = (await c.Request.ReadFormAsync()).Files.GetFile("file");
        if (f == null || f.Length is < 8 or > 5242880) return Results.BadRequest();
        using var stream = new MemoryStream(); await f.CopyToAsync(stream); var bytes = stream.ToArray();
        Check(f.ContentType switch
        {
            "application/pdf" => bytes.AsSpan().StartsWith("%PDF-"u8) && Encoding.ASCII.GetString(bytes.TakeLast(1024).ToArray()).Contains("%%EOF"),
            "image/jpeg" => bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 }) && bytes[^2] == 255 && bytes[^1] == 217,
            "image/png" => bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) && bytes.Length > 32 && bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8),
            _ => false
        }, "Chỉ nhận PDF, JPEG hoặc PNG đúng định dạng, tối đa 5 MB");
        lock (db)
        {
            var t = Find(id); if (t == null || Role(t, User(c)) is not ("owner" or "editor")) return Results.Forbid();
            var fileId = Guid.NewGuid().ToString("N");
            var ext = f.ContentType switch { "application/pdf" => ".pdf", "image/jpeg" => ".jpg", _ => ".png" };
            var name = Path.GetFileNameWithoutExtension(f.FileName) + ext;
            Cmd("INSERT INTO docs VALUES(@p0,@p1,@p2,@p3,@p4)", fileId, id, name, f.ContentType, bytes).ExecuteNonQuery();
            return Results.Ok(new { id = fileId });
        }
    });
    api.MapMethods("/trips/{id}/docs/{file}", ["GET", "DELETE"], (HttpContext c, string id, string file) =>
    {
        lock (db)
        {
            var t = Find(id); if (t == null || Role(t, User(c)) == null) return Results.Forbid();
            if (c.Request.Method == "DELETE")
            {
                if (Role(t, User(c)) == "viewer") return Results.Forbid();
                Cmd("DELETE FROM docs WHERE trip=@p0 AND id=@p1", id, file).ExecuteNonQuery(); return Results.Ok();
            }
            using var cmd = Cmd("SELECT body,name,type FROM docs WHERE trip=@p0 AND id=@p1", id, file);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return Results.NotFound();
            c.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File((byte[])r[0], r.GetString(2), r.GetString(1));
        }
    });
    List<Alert> Generate()
    {
        lock (db)
        {
            var now = DateTime.UtcNow.AddHours(7);
            var result = new List<Alert>();
            foreach (var t in All())
            {
                if (t.Plan.Start == DateOnly.FromDateTime(now.AddDays(1))) result.Add(new(t.Id, "Ngày mai khởi hành · " + t.Plan.Title));
                foreach (var a in t.Plan.Activities.Where(x => x.Day == DateOnly.FromDateTime(now) || x.Day == DateOnly.FromDateTime(now.AddHours(1))))
                {
                    var time = a.Day.ToDateTime(TimeOnly.ParseExact(a.Start, "HH:mm"));
                    if (time > now && time <= now.AddHours(1)) result.Add(new(t.Id, a.Start + " · " + a.Name + " · " + t.Plan.Title));
                }
            }
            return result;
        }
    }
    alerts.Generate = Generate;
    api.MapGet("/alerts", (HttpContext c) =>
    {
        lock (db)
        {
            var ids = All().Where(t => Role(t, User(c)) != null).Select(t => t.Id).ToHashSet();
            return alerts.Items.Where(a => ids.Contains(a.Id)).ToArray();
        }
    });
    // extensions
}
DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
void Validate(Plan p)
{
    Check(!string.IsNullOrWhiteSpace(p.Title) && !string.IsNullOrWhiteSpace(p.Destination));
    Check(p.Start != default && p.End >= p.Start && p.End.DayNumber - p.Start.DayNumber < 366, "Ngày về phải từ ngày đi, hành trình tối đa 366 ngày");
    Check(p.Activities is not null && p.Places is not null && p.Limits is not null && p.Expenses is not null && p.Packing is not null);
    bool Valid(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 200;
    var ids = new HashSet<string>();
    foreach (var a in p.Activities!)
    {
        Check(a != null && Valid(a.Id) && ids.Add(a.Id) && Valid(a.Name) && a.Day >= p.Start && a.Day <= p.End, "Kiểm tra tên và ngày của hoạt động");
        Check(TimeOnly.TryParseExact(a!.Start, "HH:mm", out var s) && TimeOnly.TryParseExact(a.End, "HH:mm", out var e) && s < e, "Giờ kết thúc phải sau giờ bắt đầu");
    }
    foreach (var day in p.Activities!.GroupBy(a => a.Day))
        Check(day.Select(a => a.OrderIndex).Order().SequenceEqual(Enumerable.Range(0, day.Count())), "Thứ tự hoạt động không hợp lệ");
    foreach (var place in p.Places!) Check(place != null && Valid(place.Name) && Valid(place.Address) && place.Lat is >= -90 and <= 90 && place.Lng is >= -180 and <= 180);
    Check(p.Total is >= 0 and <= 1000000000000 && p.Limits!.Length == 4 && p.Limits.All(x => x >= 0 && x <= p.Total) && p.Limits.Sum() <= p.Total, "Phân bổ vượt tổng ngân sách");
    foreach (var expense in p.Expenses!) Check(expense != null && expense.Amount is > 0 and <= 1000000000000 && expense.Currency is "VND" or "USD" or "EUR" && expense.Category is >= 0 and < 4 && (string.IsNullOrEmpty(expense.ActivityId) || ids.Contains(expense.ActivityId)), "Kiểm tra số tiền và hoạt động");
    foreach (var item in p.Packing!) Check(item != null && Valid(item.Name) && item.Category is >= 0 and < 3);
    // validation
}

