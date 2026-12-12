using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.DataProtection;
using Rhythmory;

var builder = WebApplication.CreateBuilder(args);

var spotifyClientId = builder.Configuration["Spotify:ClientId"];
var spotifyClientSecret = builder.Configuration["Spotify:ClientSecret"];

builder.Services.AddHttpClient("SpotifyApi", client =>
{
    client.BaseAddress = new Uri("https://api.spotify.com/");
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddHttpClient("SpotifyAccounts", client =>
{
    client.BaseAddress = new Uri("https://accounts.spotify.com/");
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.AddScoped<SpotifyApiClient>();

var keyPath = builder.Configuration["DataProtection:KeyPath"];
var dataProtection = builder.Services.AddDataProtection();
if (!string.IsNullOrWhiteSpace(keyPath))
{
    Directory.CreateDirectory(keyPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(options =>
    {
        options.Cookie.Name = "Rhythmory.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    })
    .AddOAuth("Spotify", options =>
    {
        options.ClientId = spotifyClientId ?? string.Empty;
        options.ClientSecret = spotifyClientSecret ?? string.Empty;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.CallbackPath = "/signin-spotify";
        options.AuthorizationEndpoint = "https://accounts.spotify.com/authorize";
        options.TokenEndpoint = "https://accounts.spotify.com/api/token";
        options.UserInformationEndpoint = "https://api.spotify.com/v1/me";
        options.Scope.Clear();
        options.Scope.Add("user-top-read");
        options.Scope.Add("user-read-private");
        options.SaveTokens = true;
        options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");
        options.ClaimActions.MapJsonKey(ClaimTypes.Name, "display_name");
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

        options.Events.OnCreatingTicket = async context =>
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                context.Options.UserInformationEndpoint);
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", context.AccessToken);

            using var response = await context.Backchannel.SendAsync(
                request,
                context.HttpContext.RequestAborted);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(
                context.HttpContext.RequestAborted);
            using var profile = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: context.HttpContext.RequestAborted);

            context.RunClaimActions(profile.RootElement);
        };

        options.Events.OnRemoteFailure = context =>
        {
            context.HandleResponse();
            context.Response.Redirect("/?authError=1");
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers["Cache-Control"] = "no-store";
    }

    await next();
});
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/auth/login", () =>
{
    if (string.IsNullOrWhiteSpace(spotifyClientId)
        || string.IsNullOrWhiteSpace(spotifyClientSecret))
    {
        return Results.Problem(
            title: "Spotify is not configured",
            detail: "Set Spotify:ClientId and Spotify:ClientSecret before signing in.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Challenge(
        new AuthenticationProperties { RedirectUri = "/" },
        new[] { "Spotify" });
});

app.MapPost("/auth/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization();

app.MapGet("/api/account", (ClaimsPrincipal user) =>
{
    var userId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    var displayName = user.Identity?.Name;

    return Results.Ok(new
    {
        userId,
        displayName = string.IsNullOrWhiteSpace(displayName) ? "Spotify listener" : displayName
    });
}).RequireAuthorization();

app.MapGet(
    "/api/top-tracks",
    async (
        string? timeRange,
        HttpContext context,
        SpotifyApiClient spotify,
        CancellationToken cancellationToken) =>
    {
        var selectedRange = timeRange switch
        {
            "short_term" => "short_term",
            "long_term" => "long_term",
            _ => "medium_term"
        };

        try
        {
            var result = await spotify.GetTopTracksAsync(
                context,
                selectedRange,
                cancellationToken);
            return Results.Ok(result);
        }
        catch (SpotifyReauthorizationRequiredException)
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Unauthorized();
        }
        catch (SpotifyApiException)
        {
            return Results.Problem(
                title: "Spotify could not load your listening data",
                detail: "Please try again in a moment.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (HttpRequestException)
        {
            return Results.Problem(
                title: "Spotify is temporarily unavailable",
                detail: "Please try again in a moment.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    })
    .RequireAuthorization();

app.MapFallbackToFile("index.html");

app.Run();
