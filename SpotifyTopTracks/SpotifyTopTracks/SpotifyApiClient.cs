using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace SpotifyTopTracks;

public sealed class SpotifyApiClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration)
{
    public async Task<TopTracksPayload> GetTopTracksAsync(
        HttpContext context,
        string timeRange,
        CancellationToken cancellationToken)
    {
        var accessToken = await GetValidAccessTokenAsync(context, cancellationToken);
        if (accessToken is null)
        {
            throw new SpotifyReauthorizationRequiredException();
        }

        var response = await RequestTopTracksAsync(accessToken, timeRange, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            accessToken = await RefreshAccessTokenAsync(context, cancellationToken);
            if (accessToken is null)
            {
                throw new SpotifyReauthorizationRequiredException();
            }

            response = await RequestTopTracksAsync(accessToken, timeRange, cancellationToken);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new SpotifyReauthorizationRequiredException();
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SpotifyApiException();
            }

            var spotifyResponse = await response.Content.ReadFromJsonAsync<SpotifyTopTracksResponse>(
                cancellationToken: cancellationToken);

            if (spotifyResponse is null)
            {
                throw new SpotifyApiException();
            }

            var items = spotifyResponse.Items
                .Select((track, index) => new TopTrackItem(
                    Rank: index + 1,
                    Id: track.Id ?? string.Empty,
                    Name: track.Name ?? "Unknown track",
                    Artists: string.Join(
                        ", ",
                        track.Artists
                            .Select(artist => artist.Name)
                            .Where(name => !string.IsNullOrWhiteSpace(name))),
                    AlbumName: track.Album?.Name ?? string.Empty,
                    AlbumImageUrl: track.Album?.Images
                        .OrderByDescending(image => image.Width ?? 0)
                        .FirstOrDefault()?.Url,
                    SpotifyUrl: track.ExternalUrls?.Spotify,
                    DurationMs: track.DurationMs))
                .ToList();

            return new TopTracksPayload(timeRange, items);
        }
    }

    private async Task<HttpResponseMessage> RequestTopTracksAsync(
        string accessToken,
        string timeRange,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient("SpotifyApi");
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"v1/me/top/tracks?time_range={Uri.EscapeDataString(timeRange)}&limit=20");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        return await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
    }

    private async Task<string?> GetValidAccessTokenAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var authentication = await context.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Properties is null)
        {
            return null;
        }

        var tokens = GetTokenDictionary(authentication.Properties);
        tokens.TryGetValue("access_token", out var accessToken);
        tokens.TryGetValue("expires_at", out var expiryValue);

        if (!string.IsNullOrWhiteSpace(accessToken)
            && DateTimeOffset.TryParse(expiryValue, out var expiresAt)
            && expiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return accessToken;
        }

        return await RefreshAccessTokenAsync(context, cancellationToken);
    }

    private async Task<string?> RefreshAccessTokenAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var authentication = await context.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded
            || authentication.Principal is null
            || authentication.Properties is null)
        {
            return null;
        }

        var tokens = GetTokenDictionary(authentication.Properties);
        if (!tokens.TryGetValue("refresh_token", out var refreshToken)
            || string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        var clientId = configuration["Spotify:ClientId"];
        var clientSecret = configuration["Spotify:ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new SpotifyApiException();
        }

        var client = httpClientFactory.CreateClient("SpotifyAccounts");
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/token");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        });

        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new SpotifyApiException();
        }

        var tokenResponse = await response.Content.ReadFromJsonAsync<SpotifyTokenResponse>(
            cancellationToken: cancellationToken);
        if (tokenResponse is null || string.IsNullOrWhiteSpace(tokenResponse.AccessToken))
        {
            throw new SpotifyApiException();
        }

        tokens["access_token"] = tokenResponse.AccessToken;
        tokens["refresh_token"] = string.IsNullOrWhiteSpace(tokenResponse.RefreshToken)
            ? refreshToken
            : tokenResponse.RefreshToken;
        tokens["token_type"] = "Bearer";
        tokens["expires_at"] = DateTimeOffset.UtcNow
            .AddSeconds(tokenResponse.ExpiresIn)
            .ToString("O");

        authentication.Properties.StoreTokens(
            tokens.Select(token => new AuthenticationToken
            {
                Name = token.Key,
                Value = token.Value
            }));

        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            authentication.Principal,
            authentication.Properties);

        return tokenResponse.AccessToken;
    }

    private static Dictionary<string, string> GetTokenDictionary(
        AuthenticationProperties properties) =>
        properties.GetTokens()
            .Where(token => !string.IsNullOrWhiteSpace(token.Value))
            .ToDictionary(token => token.Name, token => token.Value!);
}

public sealed record TopTracksPayload(
    string TimeRange,
    IReadOnlyList<TopTrackItem> Items);

public sealed record TopTrackItem(
    int Rank,
    string Id,
    string Name,
    string Artists,
    string AlbumName,
    string? AlbumImageUrl,
    string? SpotifyUrl,
    int DurationMs);

public sealed class SpotifyApiException : Exception { }

public sealed class SpotifyReauthorizationRequiredException : Exception { }

public sealed class SpotifyTopTracksResponse
{
    [JsonPropertyName("items")]
    public List<SpotifyTrackResponse> Items { get; init; } = new();
}

public sealed class SpotifyTrackResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("artists")]
    public List<SpotifyArtistResponse> Artists { get; init; } = new();

    [JsonPropertyName("album")]
    public SpotifyAlbumResponse? Album { get; init; }

    [JsonPropertyName("duration_ms")]
    public int DurationMs { get; init; }

    [JsonPropertyName("external_urls")]
    public SpotifyExternalUrlsResponse? ExternalUrls { get; init; }
}

public sealed class SpotifyArtistResponse
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

public sealed class SpotifyAlbumResponse
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("images")]
    public List<SpotifyImageResponse> Images { get; init; } = new();
}

public sealed class SpotifyImageResponse
{
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    [JsonPropertyName("width")]
    public int? Width { get; init; }
}

public sealed class SpotifyExternalUrlsResponse
{
    [JsonPropertyName("spotify")]
    public string? Spotify { get; init; }
}

public sealed class SpotifyTokenResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }
}
