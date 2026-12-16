# syntax=docker/dockerfile:1
# 360human API image. Build for the AWS target (arm64):
#   docker buildx build --platform linux/arm64 -t human360-api .
# The published output is framework-dependent (portable), so the SDK stage always runs on the build host's own
# architecture and only the small runtime stage is arm64/amd64 specific.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first (cached while project files do not change). Only the API and what it references are needed;
# the MAUI projects and tests are not copied (see .dockerignore).
COPY src/Human360.Api/Human360.Api.csproj src/Human360.Api/
COPY src/Human360.Application/Human360.Application.csproj src/Human360.Application/
COPY src/Human360.Domain/Human360.Domain.csproj src/Human360.Domain/
COPY src/Human360.Infrastructure/Human360.Infrastructure.csproj src/Human360.Infrastructure/
RUN dotnet restore src/Human360.Api/Human360.Api.csproj

COPY src/Human360.Api/ src/Human360.Api/
COPY src/Human360.Application/ src/Human360.Application/
COPY src/Human360.Domain/ src/Human360.Domain/
COPY src/Human360.Infrastructure/ src/Human360.Infrastructure/
# wwwroot/js is compiled with tsc and committed, so no Node is needed here.
RUN dotnet publish src/Human360.Api/Human360.Api.csproj -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
# Non-root: the official image ships an "app" user; $APP_UID is its numeric id (needed for Kubernetes-style checks).
USER $APP_UID
ENTRYPOINT ["dotnet", "Human360.Api.dll"]
