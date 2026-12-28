using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using DemandPlanner;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
var config = builder.Configuration;

services.AddSingleton<Database>();
services.AddSingleton<TokenService>();
services.AddHttpClient("forecasts", c =>
{
    c.BaseAddress = new Uri(config["ForecastUrl"]!);
    c.Timeout = TimeSpan.FromMinutes(10); // training can take a while on a slow computer
});
services.AddSingleton<Forecasts>();
services.AddSingleton<JobRunner>();
services.AddHostedService<JobScheduler>();
services.AddTransient<PlanService>();
services.AddAuthentication("CookieJwt")
    .AddScheme<AuthenticationSchemeOptions, CookieJwtHandler>("CookieJwt", null);
services.AddAuthorizationBuilder()
    .AddPolicy("Planner", p => p.RequireRole("Planner"))
    .AddPolicy("Manager", p => p.RequireRole("Manager"));
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
var hasher = new PasswordHasher<string>();
var database = app.Services.GetRequiredService<Database>();
await database.CreateTablesAsync();
if (app.Environment.IsDevelopment() && config.GetValue<bool>("Demo:Enabled") && await database.FindUserAsync("planner") is null)
{
    var password = config["Demo:Password"]!;
    await database.AddUserAsync("planner", hasher.HashPassword("planner", password), "Planner");
    await database.AddUserAsync("manager", hasher.HashPassword("manager", password), "Manager");
}

// Turns problems into a JSON message the web app can show.
app.Use(async (http, next) =>
{
    try { await next(); }
    catch (Exception x) when (!http.Response.HasStarted)
    {
        var (status, message) = x switch
        {
            UserException u => (u.Status, u.Message),
            ForecastUnavailableException => (503, "The forecasting service is not running. Start it with: python service.py"),
            BadHttpRequestException b => (b.StatusCode, "That request was not valid."),
            _ => (500, "Something went wrong. See the API's terminal for details.")
        };
        if (status == 500) app.Logger.LogError(x, "Request failed");
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new { message });
    }
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// ---- Sign-in ----

// Checked when the username doesn't exist, so both cases take equally long.
var dummyHash = hasher.HashPassword("", Guid.NewGuid().ToString());

app.MapPost("/api/auth/login", async (LoginRequest request, HttpContext http, Database db, TokenService tokens) =>
{
    var username = request.Username?.Trim() ?? "";
    var password = request.Password ?? "";
    if (username.Length is 0 or > 64 || password.Length is 0 or > 256)
        throw new UserException("Enter a username and password.");
    var user = await db.FindUserAsync(username);
    var ok = hasher.VerifyHashedPassword(username, user?.PasswordHash ?? dummyHash, password) != PasswordVerificationResult.Failed;
    if (user is null || !ok) throw new UserException("Wrong username or password.", 401);

    // Replacing the stored session id signs out every earlier session.
    var sessionId = Guid.NewGuid().ToString("N");
    await db.SetSessionAsync(user.Username, sessionId);
    http.Response.Cookies.Append(CookieJwtHandler.CookieName, tokens.Create(user, sessionId), new CookieOptions
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps || !app.Environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        MaxAge = tokens.Lifetime
    });
    return new { user.Username, user.Role };
}).RequireRateLimiting("login");

app.MapPost("/api/auth/logout", async (ClaimsPrincipal me, HttpContext http, Database db) =>
{
    await db.SetSessionAsync(Name(me), null);
    http.Response.Cookies.Delete(CookieJwtHandler.CookieName);
    return Results.NoContent();
}).RequireAuthorization();

app.MapGet("/api/auth/me", (ClaimsPrincipal me) =>
    new { username = Name(me), role = me.FindFirstValue(ClaimTypes.Role) }).RequireAuthorization();

// ---- Plans ----

app.MapGet("/api/plans", (ClaimsPrincipal me, Database db) =>
    db.PlansAsync(includeDrafts: me.IsInRole("Planner"))).RequireAuthorization();

app.MapPost("/api/plans", async (NewPlan request, ClaimsPrincipal me, PlanService plans) =>
    new { id = await plans.CreateAsync(Name(me), request.Level) }).RequireAuthorization("Planner");

app.MapGet("/api/plans/{id:long}", async (long id, ClaimsPrincipal me, Database db) =>
    new { plan = await VisibleAsync(id, me, db), lines = await db.LinesAsync(id) }).RequireAuthorization();

app.MapPut("/api/plans/{id:long}/lines/{code}", async (
    long id, string code, NewQuantity request, ClaimsPrincipal me, Database db, PlanService plans) =>
{
    await VisibleAsync(id, me, db);
    await plans.SetQuantityAsync(id, code, request.Quantity);
    return Results.NoContent();
}).RequireAuthorization("Planner");

app.MapPost("/api/plans/{id:long}/submit", async (long id, ClaimsPrincipal me, Database db, PlanService plans) =>
{
    await plans.SubmitAsync(await VisibleAsync(id, me, db));
    return Results.NoContent();
}).RequireAuthorization("Planner");

app.MapPost("/api/plans/{id:long}/decision", async (
    long id, Decision decision, ClaimsPrincipal me, Database db, PlanService plans) =>
{
    await plans.DecideAsync(await VisibleAsync(id, me, db), Name(me), decision.Approve, decision.Comment);
    return Results.NoContent();
}).RequireAuthorization("Manager");

app.MapDelete("/api/plans/{id:long}", async (long id, ClaimsPrincipal me, Database db) =>
{
    await VisibleAsync(id, me, db);
    if (!await db.DeleteDraftAsync(id)) throw new UserException("Only a draft can be deleted.", 409);
    return Results.NoContent();
}).RequireAuthorization("Planner");

app.MapGet("/api/plans/{id:long}/order.csv", async (long id, ClaimsPrincipal me, Database db) =>
{
    var plan = await VisibleAsync(id, me, db);
    if (plan.Status != "Approved") throw new UserException("Only an approved plan can be downloaded.", 409);
    // The first bytes tell Excel the file is UTF-8.
    var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(PlanService.ToCsv(await db.LinesAsync(id)))).ToArray();
    return Results.File(bytes, "text/csv", $"order-{plan.Week}.csv");
}).RequireAuthorization();

// ---- Forecast details ----

app.MapGet("/api/products/{code}/history", (string code, Forecasts forecasts) =>
    forecasts.HistoryAsync(code)).RequireAuthorization();

// ---- Model and jobs ----

app.MapGet("/api/model", (Forecasts forecasts) => forecasts.ModelAsync()).RequireAuthorization();

app.MapGet("/api/jobs", async (Database db, JobRunner jobs) => new
{
    schedule = jobs.Schedule.Select(s => new { job = s.Key, when = s.Value.ToString() }),
    forecast = await db.LatestForecastAsync(),
    runs = await db.JobRunsAsync()
}).RequireAuthorization();

app.MapPost("/api/jobs/{job}/run", async (string job, ClaimsPrincipal me, JobRunner jobs) =>
    jobs.Schedule.ContainsKey(job) ? await jobs.RunAsync(job, Name(me)) : throw new UserException("Job not found.", 404))
    .RequireAuthorization("Manager");

app.Run();

static string Name(ClaimsPrincipal me) => me.Identity!.Name!;

static async Task<Plan> VisibleAsync(long id, ClaimsPrincipal me, Database db) =>
    await db.PlanAsync(id) is { } plan && (plan.Status != "Draft" || me.IsInRole("Planner"))
        ? plan
        : throw new UserException("Plan not found.", 404);

public record LoginRequest(string? Username, string? Password);
public record NewPlan(double Level);
public record NewQuantity(int Quantity);
public record Decision(bool Approve, string? Comment);
