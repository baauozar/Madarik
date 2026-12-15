# Multi-stage build: (1) front end with Node (Tailwind + esbuild), (2) .NET publish, (3) a small runtime image that runs as a non-root user.
# Run:
#   docker build -t madarik .
#   docker run -p 8080:8080 -e ConnectionStrings__DefaultConnection="..." -e Security__AttachmentSigningKey="..." \
#     -e App__PublicBaseUrl="https://<your-domain>" -e AllowedHosts="<your-domain>" -e App__TrustedProxies__0="<proxy IP/CIDR>" \
#     -e Email__Smtp__User="..." -e Email__Smtp__Password="..." -e Email__Smtp__FromAddress="..." \
#     -v madarik-data:/app/App_Data -v madarik-uploads:/app/data/uploads madarik
#   (Data Protection keys live in the DataProtectionKeys table; to encrypt them set DataProtection__CertificatePath and DataProtection__CertificatePassword)
# Migrations are never applied automatically in production (a security decision). Before the first start, and after every
# deploy that adds a migration, apply the idempotent script to the database:
#   dotnet ef migrations script --idempotent -p src/Madarik.Infrastructure -s src/Madarik.WebUI -o migrate.sql

# --- 1) Front end ---
FROM node:26-alpine@sha256:86e5f875d14818ce8131f24a3e8936c20694140045b8f03b645e60534852424e AS assets
WORKDIR /web
COPY src/Madarik.WebUI/package.json src/Madarik.WebUI/package-lock.json ./
RUN npm ci
COPY src/Madarik.WebUI/ ./
RUN npm run build

# --- 2) Publish ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
# Every root file restore reads: SDK pin, shared props, Central Package Management versions, solution.
COPY global.json Directory.Build.props Directory.Packages.props Madarik.slnx ./
COPY src/Madarik.Domain/Madarik.Domain.csproj src/Madarik.Domain/
COPY src/Madarik.Application/Madarik.Application.csproj src/Madarik.Application/
COPY src/Madarik.Infrastructure/Madarik.Infrastructure.csproj src/Madarik.Infrastructure/
COPY src/Madarik.WebUI/Madarik.WebUI.csproj src/Madarik.WebUI/
RUN dotnet restore src/Madarik.WebUI/Madarik.WebUI.csproj
COPY src/ src/
COPY --from=assets /web/wwwroot/ src/Madarik.WebUI/wwwroot/
RUN dotnet publish src/Madarik.WebUI/Madarik.WebUI.csproj -c Release -o /app --no-restore -p:SkipAssets=true

# --- 3) Runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS runtime
# QuestPDF (certificate PDFs) needs fontconfig on Linux
# Course share images: libSkiaSharp (NoDependencies build) and libHarfBuzzSharp need only glibc and libstdc++6, which this
# image already has for .NET itself; their fonts are embedded in the Infrastructure assembly, so no font package is needed.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libfontconfig1 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./
# /app is owned by root and the app runs as a non-root user: the folders it writes to (audit archives, uploads) are
# created and handed to that user, and declared as VOLUMEs so a deploy does not wipe them. Data Protection keys are in the database.
RUN mkdir -p /app/App_Data /app/data/uploads \
    && chown -R $APP_UID:$APP_UID /app/App_Data /app/data/uploads
VOLUME ["/app/App_Data", "/app/data/uploads"]
# Uploaded images and the audit archive live in the VOLUMEs above (Storage:UploadsPath is required in production; without AuditArchivePath old audit rows stay in the database)
ENV Storage__UploadsPath=/app/data/uploads \
    Storage__AuditArchivePath=/app/App_Data/AuditArchives \
    ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
USER $APP_UID
# Host filtering (AllowedHosts) answers "Host: localhost" with 400 in production, so the check sends an allowed host name:
# the host of App:PublicBaseUrl (an appsettings file or App__PublicBaseUrl), or HEALTHCHECK_HOST when that is set.
# /health/live does not touch the database: a database outage does not restart the container.
# The check runs the app itself in --healthcheck mode (Extensions/ContainerHealthCheck.cs): no curl in the image.
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
  CMD ["dotnet", "Madarik.WebUI.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Madarik.WebUI.dll"]
