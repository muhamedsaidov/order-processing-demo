# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first: packages are restored again only when these files change.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/Messaging/Messaging.csproj src/Messaging/
COPY src/Payments.Worker/Payments.Worker.csproj src/Payments.Worker/
RUN dotnet restore src/Payments.Worker

COPY src/Messaging/ src/Messaging/
COPY src/Payments.Worker/ src/Payments.Worker/
RUN dotnet publish src/Payments.Worker --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Payments.Worker.dll"]
