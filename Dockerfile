# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY BountyHunter.sln ./
COPY src/BountyHunter.Domain/BountyHunter.Domain.csproj src/BountyHunter.Domain/
COPY src/BountyHunter.Application/BountyHunter.Application.csproj src/BountyHunter.Application/
COPY src/BountyHunter.Infrastructure/BountyHunter.Infrastructure.csproj src/BountyHunter.Infrastructure/
COPY src/BountyHunter.Host/BountyHunter.Host.csproj src/BountyHunter.Host/

RUN dotnet restore src/BountyHunter.Host/BountyHunter.Host.csproj

COPY src/ src/
RUN dotnet publish src/BountyHunter.Host/BountyHunter.Host.csproj -c Release -o /app/publish --no-restore

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_EnableDiagnostics=0

COPY --from=build /app/publish ./

USER app
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD wget -qO- http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "BountyHunter.Host.dll"]
