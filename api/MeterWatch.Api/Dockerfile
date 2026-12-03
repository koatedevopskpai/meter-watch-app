FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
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

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MeterWatch.Api.dll"]
