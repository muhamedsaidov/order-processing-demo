# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first: packages are restored again only when these files change.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/Messaging/Messaging.csproj src/Messaging/
COPY src/Orders.Api/Orders.Api.csproj src/Orders.Api/
RUN dotnet restore src/Orders.Api

COPY src/Messaging/ src/Messaging/
COPY src/Orders.Api/ src/Orders.Api/
RUN dotnet publish src/Orders.Api --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Orders.Api.dll"]
