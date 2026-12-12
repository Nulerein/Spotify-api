FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["SpotifyTopTracks/SpotifyTopTracks/SpotifyTopTracks.csproj", "SpotifyTopTracks/SpotifyTopTracks/"]
RUN dotnet restore "SpotifyTopTracks/SpotifyTopTracks/SpotifyTopTracks.csproj"

COPY . .
WORKDIR /src/SpotifyTopTracks/SpotifyTopTracks
RUN dotnet publish "SpotifyTopTracks.csproj" --configuration Release --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R 1654:1654 /home/app
USER 1654

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "SpotifyInsights.dll"]
