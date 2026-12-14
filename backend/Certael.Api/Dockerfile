FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:ed034a8bf0b24ded0cbbac07e17825d8e9ebfe21e308191d0f7421eaf5ad4664 AS build
WORKDIR /src
COPY . .
RUN dotnet publish backend/Certael.Api/Certael.Api.csproj -c Release -o /out
# Alpine ships OpenSSL 3.5, which .NET needs for ML-DSA signatures and the hybrid
# X25519MLKEM768 TLS key exchange. Ubuntu 24.04 images ship OpenSSL 3.0 (neither).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:21c3f9798416cba4c0576a947c286231cb71ea2884896cb968253f5c9668f930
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
