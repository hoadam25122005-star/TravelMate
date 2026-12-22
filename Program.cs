using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using TravelMate;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<Auth>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealth>("database");
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = Documents.MaxSize + 65536);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Documents.MaxSize + 65536);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<Auth>((options, auth) =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new()
    {
        ValidIssuer = Auth.Issuer,
        ValidAudience = Auth.Audience,
        IssuerSigningKey = auth.SigningKey,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(5)
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            var session = context.Principal?.FindFirst("sid")?.Value;
            var user = context.Principal?.FindFirst("sub")?.Value;
            var store = context.HttpContext.RequestServices.GetRequiredService<Store>();
            if (!Guid.TryParse(session, out var sid) || !Guid.TryParse(user, out var uid) ||
                !store.Read(s => s.Sessions.Any(row => row.Id == sid && row.UserId == uid && row.Expires > DateTimeOffset.UtcNow)))
                context.Fail("Session expired.");
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

SQLitePCL.Batteries_V2.Init();
var app = builder.Build();
app.Services.GetRequiredService<Store>();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; frame-src https://www.openstreetmap.org; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "no-store";
    var start = System.Diagnostics.Stopwatch.GetTimestamp();
    await next(context);
    if (context.Request.Path.StartsWithSegments("/api"))
        app.Logger.LogInformation("HTTP {Method} {Endpoint} returned {Status} in {ElapsedMs:F1}ms ({TraceId})",
            context.Request.Method, (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText,
            context.Response.StatusCode, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
            context.TraceIdentifier);
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = response => response.Context.Response.Headers.CacheControl = "no-cache"
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapAuth();
var api = app.MapGroup("/api").RequireAuthorization();
api.MapTrips();
api.MapTravelFeatures();
api.MapDocuments();
api.MapExport();
api.MapGet("/locations", (string? q, string? category) => Catalog.Search(q, category));
api.MapGet("/budget/options", () => new { Categories = TripRules.Categories, RatesToVnd = TripRules.Rates });
api.MapGet("/checklist/groups", () => TripRules.ChecklistGroups);
api.MapGet("/admin/audit", (HttpContext http, Store store, IConfiguration config, int page = 1, int pageSize = 30) =>
{
    if (!Auth.IsAdmin(config, Auth.User(http)))
        throw new ApiError(403, "Cần quyền quản trị.");
    return store.Audit(Math.Max(1, page), Math.Clamp(pageSize, 1, 100));
});
app.Run();
