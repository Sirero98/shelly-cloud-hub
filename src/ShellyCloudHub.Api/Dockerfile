FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/ShellyCloudHub.Api/ShellyCloudHub.Api.csproj src/ShellyCloudHub.Api/
RUN dotnet restore src/ShellyCloudHub.Api/ShellyCloudHub.Api.csproj

COPY src/ShellyCloudHub.Api/ src/ShellyCloudHub.Api/
RUN dotnet publish src/ShellyCloudHub.Api/ShellyCloudHub.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
RUN mkdir -p /app/data && chown -R $APP_UID:$APP_UID /app/data

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "ShellyCloudHub.Api.dll"]
