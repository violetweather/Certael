FROM node:26.15.1-bookworm-slim@sha256:91800df00693b328158b9ed5ed77eb28d63afdba500fed37789eed57dc17e214 AS console-build
WORKDIR /src/console
RUN corepack enable
COPY console/package.json console/pnpm-lock.yaml console/pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile
COPY console/ ./
RUN pnpm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY . .
RUN dotnet publish backend/Certael.Console.Bff/Certael.Console.Bff.csproj -c Release -o /out -p:BuildConsole=false
COPY --from=console-build /src/console/dist /out/wwwroot
# Alpine ships OpenSSL 3.5, which .NET needs for ML-DSA signatures and the hybrid
# X25519MLKEM768 TLS key exchange. Ubuntu 24.04 images ship OpenSSL 3.0 (neither).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine@sha256:2ed709f1f77e0d3fd033bbf28d8b183ad636e0fe7aae11eb6a58c78b5d5ea11c
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/violetweather/Certael" \
      org.opencontainers.image.revision="$SOURCE_REVISION" \
      org.opencontainers.image.licenses="Apache-2.0"
WORKDIR /app
COPY --from=build /out .
COPY LICENSE /licenses/LICENSE
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Certael.Console.Bff.dll"]
