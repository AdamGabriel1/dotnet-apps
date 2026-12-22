# syntax=docker/dockerfile:1

# ----------------------------------------------------------------------------
# Estágio 1: build (SDK completo) — camadas de restore isoladas para cache
# ----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Copia apenas os arquivos que alimentam o restore: qualquer mudança de código
# não invalida a camada de pacotes NuGet.
COPY Directory.Build.props nuget.config global.json ./
COPY src/SecretVault.Core/SecretVault.Core.csproj src/SecretVault.Core/
COPY src/SecretVault.Api/SecretVault.Api.csproj src/SecretVault.Api/
RUN dotnet restore src/SecretVault.Api

# Agora sim: código-fonte completo + publicação em Release.
COPY . .
RUN dotnet publish src/SecretVault.Api \
    -c Release \
    -o /app \
    --no-restore \
    /p:UseAppHost=false

# ----------------------------------------------------------------------------
# Estágio 2: runtime (somente ASP.NET Core) — imagem final enxuta
# ----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

# curl apenas para o HEALTHCHECK do compose
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

# Usuário sem privilégios
RUN useradd --uid 1001 --create-home vaultuser

COPY --from=build /app .
RUN mkdir -p /data && chown -R vaultuser:vaultuser /app /data
USER vaultuser

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080
VOLUME ["/data"]

# Migrations + bootstrap do root token acontecem no entrypoint (Program.cs).
ENTRYPOINT ["dotnet", "SecretVault.Api.dll"]
