# ---------- Build ----------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY DocIndexPipeline.sln ./
COPY src/DocIndexPipeline.Api/DocIndexPipeline.Api.csproj src/DocIndexPipeline.Api/
COPY tests/DocIndexPipeline.UnitTests/DocIndexPipeline.UnitTests.csproj tests/DocIndexPipeline.UnitTests/
COPY tests/DocIndexPipeline.IntegrationTests/DocIndexPipeline.IntegrationTests.csproj tests/DocIndexPipeline.IntegrationTests/
RUN dotnet restore

COPY . .
RUN dotnet test -c Release --no-restore
RUN dotnet publish src/DocIndexPipeline.Api/DocIndexPipeline.Api.csproj -c Release -o /out --no-restore

# ---------- Runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
RUN mkdir -p /app/data && chown -R $APP_UID:$APP_UID /app
USER $APP_UID

COPY --from=build /out ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__Default="Data Source=/app/data/docindex.db" \
    Ingest__StoragePath=/app/data/storage \
    Ingest__AuthorizedDirectory=/app/data/incoming

EXPOSE 8080
ENTRYPOINT ["dotnet", "DocIndexPipeline.Api.dll"]
