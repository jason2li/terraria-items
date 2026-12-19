# Terraria Items: serves the item browser and re-syncs it from terraria.wiki.gg on a schedule.
#   docker build -t terraria-items .
#   docker run -d -p 8080:8080 -v /mnt/user/appdata/terraria-items:/data terraria-items

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY TerrariaItems.sln ./
COPY src/TerrariaItems.Sync/TerrariaItems.Sync.csproj src/TerrariaItems.Sync/
COPY src/TerrariaItems.Server/TerrariaItems.Server.csproj src/TerrariaItems.Server/
RUN dotnet restore src/TerrariaItems.Server/TerrariaItems.Server.csproj
COPY src/ src/
# Framework-dependent and architecture-neutral, so one build serves amd64 and arm64 images.
RUN dotnet publish src/TerrariaItems.Server/TerrariaItems.Server.csproj -c Release -o /app --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG VERSION=dev
LABEL org.opencontainers.image.title="Terraria Items" \
      org.opencontainers.image.description="Searchable Terraria item database with recipes, related items and version history, synced from the official Terraria wiki." \
      org.opencontainers.image.version="${VERSION}"

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DATA_DIR=/data \
    SYNC_INTERVAL_HOURS=24 \
    PUID=99 \
    PGID=100 \
    UMASK=022

WORKDIR /app
COPY --from=build /app ./
COPY --chmod=755 docker/entrypoint.sh /entrypoint.sh

VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=60s --timeout=10s --start-period=30s --retries=3 \
    CMD ["dotnet", "/app/TerrariaItems.Server.dll", "--healthcheck"]
ENTRYPOINT ["/entrypoint.sh"]
