FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY mcp/MeterWatch.Mcp/MeterWatch.Mcp.csproj mcp/MeterWatch.Mcp/
RUN dotnet restore mcp/MeterWatch.Mcp/MeterWatch.Mcp.csproj

COPY mcp/MeterWatch.Mcp/ mcp/MeterWatch.Mcp/
RUN dotnet publish mcp/MeterWatch.Mcp/MeterWatch.Mcp.csproj \
    --configuration Release \
    --no-restore \
    --output /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app

# Pull the Debian security updates that are newer than the base image's package snapshot.
USER root
RUN apt-get update \
    && apt-get upgrade -y \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .
USER $APP_UID

ENV ASPNETCORE_URLS=http://+:8081
EXPOSE 8081

ENTRYPOINT ["dotnet", "MeterWatch.Mcp.dll"]
