FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /src
COPY . .
RUN dotnet publish backend/Certael.AnalyticsWorker/Certael.AnalyticsWorker.csproj -c Release -o /app /p:UseAppHost=false
# Alpine ships OpenSSL 3.5, which .NET needs for ML-DSA signatures and the hybrid
# X25519MLKEM768 TLS key exchange. Ubuntu 24.04 images ship OpenSSL 3.0 (neither).
FROM mcr.microsoft.com/dotnet/runtime:11.0-alpine@sha256:7600c526761f7d35396fb90a053f27e17777cff3d3cbe78687cd69f359a40ed1
# Npgsql loads GSSAPI when negotiating PostgreSQL connections.
RUN apk add --no-cache krb5-libs
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/violetweather/Certael" \
      org.opencontainers.image.revision="$SOURCE_REVISION" \
      org.opencontainers.image.licenses="Apache-2.0"
WORKDIR /app
COPY --from=build /app .
COPY LICENSE /licenses/LICENSE
USER $APP_UID
ENTRYPOINT ["dotnet", "Certael.AnalyticsWorker.dll"]
