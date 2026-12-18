# Builds and runs TransitX in a Linux container, for hosts such as Render.
# Secrets are never baked in: the host supplies ConnectionStrings__TransitX at run time.

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /source
COPY src/TransitX/TransitX.csproj src/TransitX/
RUN dotnet restore src/TransitX/TransitX.csproj
COPY src/TransitX/ src/TransitX/
RUN dotnet publish src/TransitX/TransitX.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app
COPY --from=build /app ./
# The host terminates HTTPS and forwards the original scheme and client address.
# Container files are replaced on every restart, so sign-in keys are kept in the database.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    DataProtection__KeyStore=Database
EXPOSE 8080
USER $APP_UID
# Listen on the port the host assigns in PORT, or 8080 when it assigns none.
ENTRYPOINT ["/bin/sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-8080} exec dotnet TransitX.dll"]
