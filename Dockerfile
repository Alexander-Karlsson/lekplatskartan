FROM node:24-bookworm-slim AS web-build
WORKDIR /build/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
ARG VITE_MAP_STYLE_URL
ARG VITE_PMTILES_URL
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /build
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Lekplatskartan.Api/Lekplatskartan.Api.csproj src/Lekplatskartan.Api/
COPY src/Lekplatskartan.Domain/Lekplatskartan.Domain.csproj src/Lekplatskartan.Domain/
RUN dotnet restore src/Lekplatskartan.Api
COPY src/ src/
COPY models/ models/
RUN dotnet publish src/Lekplatskartan.Api -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_gcServer=0
COPY --from=api-build /app/publish ./
COPY --from=web-build /build/web/dist ./wwwroot/
RUN mkdir -p /app/App_Data/mail /app/App_Data/uploads && chown -R "$APP_UID" /app/App_Data
USER $APP_UID
EXPOSE 8080
# Fly and other orchestrators probe the HTTP health endpoints.
CMD ["dotnet", "Lekplatskartan.Api.dll"]
