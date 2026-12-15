FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /src
COPY . .
RUN dotnet publish backend/Certael.Api/Certael.Api.csproj -c Release -o /out
# Alpine ships OpenSSL 3.5, which .NET needs for ML-DSA signatures and the hybrid
# X25519MLKEM768 TLS key exchange. Ubuntu 24.04 images ship OpenSSL 3.0 (neither).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine@sha256:2ed709f1f77e0d3fd033bbf28d8b183ad636e0fe7aae11eb6a58c78b5d5ea11c
# Npgsql loads GSSAPI when negotiating PostgreSQL connections.
RUN apk add --no-cache krb5-libs
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/violetweather/Certael" \
      org.opencontainers.image.revision="$SOURCE_REVISION" \
      org.opencontainers.image.licenses="Apache-2.0"
WORKDIR /app
COPY --from=build /out .
COPY LICENSE /licenses/LICENSE
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Certael.Api.dll"]
