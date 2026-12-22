using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TravelMate;

public sealed class Auth(Store store, IConfiguration config, PasswordHasher<string> passwords)
{
    public const string Issuer = "TravelMate";
    public const string Audience = "TravelMate.Client";
    private const string RefreshCookie = "travelmate_refresh";
    private readonly string dummyPassword = passwords.HashPassword("invalid", Guid.NewGuid().ToString());
    public SymmetricSecurityKey SigningKey { get; } = new(Convert.FromBase64String(
        config["TravelMate:JwtKey"] ?? store.GetOrCreateSecret(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))));

    public static string Token() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public IResult Register(Credentials input, bool cookie, HttpContext http)
    {
        var email = Email(input.Email);
        var password = input.Password;
        if (password is null || password.Length is < 8 or > 128)
            throw new ApiError(400, "Mật khẩu cần từ 8 đến 128 ký tự.");
        var name = TripRules.Required(input.Name, 100, "Tên hiển thị");
        var account = new Account(Guid.NewGuid(), email, passwords.HashPassword(email, password), name, new());
        var raw = Token();
        var session = store.Write((state, tx) =>
        {
            if (state.Accounts.Any(item => item.Email == email))
                throw new ApiError(409, "Email đã được đăng ký.");
            state.Accounts.Add(account);
            tx.Actor = account.Id;
            return AddSession(state, account.Id, raw);
        }, "auth.register");
        return Respond(http, account, session, raw, cookie, 201);
    }

    public IResult Login(Credentials input, bool cookie, HttpContext http)
    {
        var email = Email(input.Email);
        var password = input.Password ?? "";
        if (password.Length > 128)
            throw new ApiError(401, "Email hoặc mật khẩu không đúng.");
        var account = store.Read(state => state.Accounts.Find(user => user.Email == email));
        var result = passwords.VerifyHashedPassword(email, account?.PasswordHash ?? dummyPassword, password);
        if (account is null || result == PasswordVerificationResult.Failed)
            throw new ApiError(401, "Email hoặc mật khẩu không đúng.");
        var raw = Token();
        var session = store.Write((state, _) =>
        {
            if (result == PasswordVerificationResult.SuccessRehashNeeded)
            {
                var index = state.Accounts.FindIndex(user => user.Id == account.Id);
                state.Accounts[index] = account with { PasswordHash = passwords.HashPassword(email, password) };
            }
            return AddSession(state, account.Id, raw);
        }, "auth.login", account.Id);
        return Respond(http, account, session, raw, cookie);
    }

    public IResult Refresh(RefreshInput input, HttpContext http)
    {
        var cookie = string.IsNullOrEmpty(input.RefreshToken);
        var current = ReadRefresh(input, http);
        if (current is null)
            throw new ApiError(401, "Phiên đăng nhập đã hết hạn.");
        var raw = Token();
        var result = store.Write((state, tx) =>
        {
            var index = state.Sessions.FindIndex(item => item.RefreshHash == current && item.Expires > DateTimeOffset.UtcNow);
            if (index < 0)
                throw new ApiError(401, "Phiên đăng nhập đã hết hạn.");
            var session = state.Sessions[index] with { RefreshHash = Hash(raw) };
            state.Sessions[index] = session;
            tx.Actor = session.UserId;
            return (Account: state.Accounts.Single(user => user.Id == session.UserId), Session: session);
        }, "auth.refresh");
        return Respond(http, result.Account, result.Session, raw, cookie);
    }

    public IResult Logout(RefreshInput input, HttpContext http)
    {
        var current = ReadRefresh(input, http);
        var sid = http.User.FindFirst("sid")?.Value;
        store.Write((state, tx) =>
        {
            var session = state.Sessions.Find(item =>
                (current is not null && item.RefreshHash == current) || item.Id.ToString() == sid);
            if (session is not null)
            {
                state.Sessions.Remove(session);
                tx.Actor = session.UserId;
                tx.Audit("auth.logout", null);
            }
            return 0;
        });
        http.Response.Cookies.Delete(RefreshCookie, CookieOptions(http));
        return Results.NoContent();
    }

    private static string? ReadRefresh(RefreshInput input, HttpContext http)
    {
        var raw = input.RefreshToken ?? http.Request.Cookies[RefreshCookie];
        return raw is { Length: 43 } ? Hash(raw) : null;
    }

    private static Session AddSession(State state, Guid uid, string raw)
    {
        var now = DateTimeOffset.UtcNow;
        state.Sessions.RemoveAll(item => item.Expires <= now);
        var session = new Session(Guid.NewGuid(), uid, Hash(raw), now.AddDays(14));
        state.Sessions.Add(session);
        return session;
    }

    private IResult Respond(HttpContext http, Account user, Session session, string refresh, bool cookie, int status = 200)
    {
        var now = DateTime.UtcNow;
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity([new("sub", user.Id.ToString()), new("email", user.Email),
                new("sid", session.Id.ToString())]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(15),
            SigningCredentials = new(SigningKey, SecurityAlgorithms.HmacSha256)
        });
        if (cookie)
        {
            var options = CookieOptions(http);
            options.Expires = session.Expires;
            http.Response.Cookies.Append(RefreshCookie, refresh, options);
        }
        return Results.Json(new { AccessToken = access, RefreshToken = cookie ? null : refresh, ExpiresIn = 900, User = Public(user) },
            statusCode: status);
    }

    private static CookieOptions CookieOptions(HttpContext http) => new()
    {
        HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth"
    };

    public static string Email(string? value)
    {
        var email = value?.Trim().ToLowerInvariant();
        if (email is null || email.Length > 254 || !new EmailAddressAttribute().IsValid(email) ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new ApiError(400, "Địa chỉ email không hợp lệ.");
        return email;
    }

    public static Guid User(HttpContext http) => Guid.Parse(http.User.FindFirst("sub")!.Value);
    public object Public(Account user) => new { user.Id, user.Email, user.Name, user.Preferences, IsAdmin = IsAdmin(config, user.Id) };
    public static bool IsAdmin(IConfiguration config, Guid userId)
    {
        var ids = config["TravelMate:AdminUserIds"]?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
        return ids.Any(id => Guid.TryParse(id, out var configured) && configured == userId);
    }
}

public static class AuthEndpoints
{
    public static void MapAuth(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").RequireRateLimiting("auth");
        auth.MapPost("/register", (Credentials input, Auth service, HttpContext http, bool cookie = false)
            => service.Register(input, cookie, http));
        auth.MapPost("/login", (Credentials input, Auth service, HttpContext http, bool cookie = false)
            => service.Login(input, cookie, http));
        auth.MapPost("/refresh", (RefreshInput input, Auth service, HttpContext http) => service.Refresh(input, http));
        auth.MapPost("/logout", (RefreshInput input, Auth service, HttpContext http) => service.Logout(input, http));
        app.MapGet("/api/profile", (Store store, Auth service, HttpContext http) =>
            store.Read(s => service.Public(s.Accounts.Single(u => u.Id == Auth.User(http))))).RequireAuthorization();
        app.MapPut("/api/profile", (ProfileUpdate input, Store store, Auth service, HttpContext http) =>
        {
            var uid = Auth.User(http);
            var name = TripRules.Required(input.Name, 100, "Tên hiển thị");
            var preferences = input.Preferences ?? new Preferences();
            if (preferences.Budget is < 0 or > 1_000_000_000_000 ||
                preferences.Pace is not ("relaxed" or "balanced" or "active"))
                throw new ApiError(400, "Ngân sách hoặc nhịp độ không hợp lệ.");
            preferences = preferences with { Cuisine = TripRules.Optional(preferences.Cuisine, 120, "Ẩm thực") };
            return store.Write((s, _) =>
            {
                var index = s.Accounts.FindIndex(u => u.Id == uid);
                var updated = s.Accounts[index] with { Name = name, Preferences = preferences };
                s.Accounts[index] = updated;
                return service.Public(updated);
            }, "profile.update", uid);
        }).RequireAuthorization();
    }
}

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken cancellationToken)
    {
        var (status, message) = exception switch
        {
            ApiError error => (error.Status, error.Message),
            Microsoft.AspNetCore.Http.BadHttpRequestException error => (error.StatusCode, "Yêu cầu không hợp lệ."),
            InvalidDataException => (400, "Dữ liệu tải lên không hợp lệ hoặc quá lớn."),
            _ => (500, "Có lỗi xảy ra. Vui lòng thử lại.")
        };
        if (status == 500)
            logger.LogError(exception, "Unhandled API exception ({TraceId})", http.TraceIdentifier);
        await Results.Problem(title: message, statusCode: status,
            extensions: new Dictionary<string, object?> { ["traceId"] = http.TraceIdentifier }).ExecuteAsync(http);
        return true;
    }
}
