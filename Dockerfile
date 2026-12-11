FROM node:24-bookworm-slim@sha256:115c0283a4266dd3efe6c0cd3841738842d8fd66fb8b4fd2eebbaee2ff7d27b8 AS web-build
WORKDIR /build/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
ARG VITE_MAP_STYLE_URL
ARG VITE_PMTILES_URL
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS api-build
WORKDIR /build
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Lekplatskartan.Api/Lekplatskartan.Api.csproj src/Lekplatskartan.Api/
COPY src/Lekplatskartan.Domain/Lekplatskartan.Domain.csproj src/Lekplatskartan.Domain/
RUN dotnet restore src/Lekplatskartan.Api
COPY src/ src/
COPY models/ models/
RUN dotnet publish src/Lekplatskartan.Api -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS runtime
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
