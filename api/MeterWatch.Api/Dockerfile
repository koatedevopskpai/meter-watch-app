FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY api/MeterWatch.Api/MeterWatch.Api.csproj api/MeterWatch.Api/
RUN dotnet restore api/MeterWatch.Api/MeterWatch.Api.csproj

COPY api/MeterWatch.Api/ api/MeterWatch.Api/
RUN dotnet publish api/MeterWatch.Api/MeterWatch.Api.csproj \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Pull the Debian security updates that are newer than the base image's package snapshot.
USER root
RUN apt-get update \
    && apt-get upgrade -y \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "MeterWatch.Api.dll"]
