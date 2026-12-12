# Rhythmory

A small Spotify listening dashboard built with ASP.NET Core. Sign in with Spotify and view your top tracks across three time ranges.

## System Architecture Diagram

```mermaid
flowchart LR
    Browser["Browser"]
    subgraph App["Rhythmory web app · ASP.NET Core 10"]
        Static["Static dashboard"]
        Api["Minimal API"]
        OAuth["Spotify OAuth and cookie session"]
        Client["SpotifyApiClient"]
        Protection["Data Protection"]
    end
    subgraph Spotify["Spotify platform"]
        Accounts["Spotify Accounts"]
        WebApi["Spotify Web API"]
    end
    subgraph Runtime["Docker Compose"]
        WebContainer["Web container"]
        KeyVolume["Persistent key volume"]
    end

    Browser -->|GET /| Static
    Browser -->|fetch account and top tracks| Api
    Browser -->|/auth/login| OAuth
    OAuth -->|authorization code flow| Accounts
    Accounts -->|/signin-spotify callback and tokens| OAuth
    OAuth -->|GET /v1/me| WebApi
    OAuth -->|encrypted HTTP-only cookie| Browser
    Api -->|user access token| Client
    Client -->|Bearer token, top tracks| WebApi
    Client -->|refresh token exchange| Accounts
    WebContainer --> App
    WebContainer --> KeyVolume
    KeyVolume --> Protection
```

Tracks are fetched from Spotify when the dashboard requests them. This version has no application database or background sync worker yet.
## What works in this first version

- Spotify sign-in with the Authorization Code flow
- A protected, HTTP-only app session
- Top tracks for the last 4 weeks, last 6 months, or all time
- Access-token refresh when Spotify tokens expire
- Responsive web dashboard
- Docker build and local Compose setup
- Health endpoint at /health

The app requests read-only access to the user's profile and top tracks. It fetches tracks when the dashboard is opened and does not store listening history in a database. Responses from the app API are marked `Cache-Control: no-store`. The current data-handling notice is available at [Data handling](SpotifyTopTracks/SpotifyTopTracks/wwwroot/privacy.html).

## Requirements

- .NET 10 SDK for local development
- A Spotify Developer Dashboard app
- A Spotify account that can authorize the development app

Spotify's Personal access is limited to the app owner plus five added users, and the app owner needs Premium. Public integrations for end users require Business access, which requires a registered business, verification, and Spotify approval. This project remains a learning demo until its exact data use and intended audience have been confirmed against Spotify's policy and access tier. See the [Spotify access tier docs](https://developer.spotify.com/business/documentation/web-api/concepts/access-tiers).

## Spotify setup

1. Create an app in the Spotify Developer Dashboard.
2. Add this exact redirect URI to the app:

       http://127.0.0.1:5080/signin-spotify

3. Request only these scopes:

       user-top-read user-read-private

### Run locally

From the repository root, store credentials with .NET User Secrets:

    dotnet user-secrets set "Spotify:ClientId" "YOUR_CLIENT_ID" --project SpotifyTopTracks/SpotifyTopTracks/SpotifyTopTracks.csproj
    dotnet user-secrets set "Spotify:ClientSecret" "YOUR_CLIENT_SECRET" --project SpotifyTopTracks/SpotifyTopTracks/SpotifyTopTracks.csproj
    dotnet run --project SpotifyTopTracks/SpotifyTopTracks/SpotifyTopTracks.csproj

Open:

    http://127.0.0.1:5080

### Run with Docker Compose

Copy .env.example to .env and enter the Spotify client ID and secret. Then run:

    docker compose up --build

Open:

    http://127.0.0.1:5080

Compose stores ASP.NET Core Data Protection keys in a named volume so an app restart does not invalidate existing sign-in cookies.

## Configuration

| Setting | Purpose |
| --- | --- |
| Spotify:ClientId | Spotify Developer Dashboard client ID |
| Spotify:ClientSecret | Spotify Developer Dashboard client secret |
| DataProtection:KeyPath | Optional directory for persistent cookie-encryption keys |

For local work, use .NET User Secrets. For deployment, provide the settings as environment variables and serve the app over HTTPS. Never commit a real client secret.

## Spotify policy checkpoint

Spotify announced updated Developer Terms and Policy that apply to existing developers from January 7, 2027. The updated policy says not to analyze Spotify Content or the Spotify Service, including to create derived listening metrics, benchmarking, or user metrics. For now, this roadmap leaves out saved top-track snapshots, rank-change charts, and background collection. Confirm that Rhythmory's use case is allowed before building analytics or making the app available to other users.

- [Spotify's announcement and effective date](https://developer.spotify.com/blog/2026-12-08-updates-to-spotify-for-developers)
- [Spotify Developer Policy](https://developer.spotify.com/policy)

## Current limits

This is the first SaaS-shaped slice: one web app, Spotify sign-in, a personal dashboard, and a local-session disconnect flow. It has no application database, background sync, billing, or public multi-user deployment configuration. Historical snapshots and derived listening metrics are out of the roadmap until Spotify's rules clearly allow this use case.

Spotify users can revoke access at any time from their account settings. Signing out clears the app session.
