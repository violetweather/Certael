FROM node:22.22.3-bookworm-slim@sha256:e21fc383b50d5347dc7a9f1cae45b8f4e2f0d39f7ade28e4eef7d2934522b752 AS console-build
WORKDIR /src/console
RUN corepack enable
COPY console/package.json console/pnpm-lock.yaml console/pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile
COPY console/ ./
RUN pnpm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:ed034a8bf0b24ded0cbbac07e17825d8e9ebfe21e308191d0f7421eaf5ad4664 AS build
WORKDIR /src
COPY . .
RUN dotnet publish backend/Certael.Console.Bff/Certael.Console.Bff.csproj -c Release -o /out -p:BuildConsole=false
COPY --from=console-build /src/console/dist /out/wwwroot
# Alpine ships OpenSSL 3.5, which .NET needs for ML-DSA signatures and the hybrid
# X25519MLKEM768 TLS key exchange. Ubuntu 24.04 images ship OpenSSL 3.0 (neither).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:21c3f9798416cba4c0576a947c286231cb71ea2884896cb968253f5c9668f930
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
