# Build from the repository root:  docker build -f src/Widgt.Server/Dockerfile -t widgt .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet publish src/Widgt.Server/Widgt.Server.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app ./
# Deployed widgets and the SQLite database live here; mount a volume to keep them.
RUN mkdir -p /app/data && chown -R app:app /app/data
VOLUME /app/data
USER app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Orchestrators can probe GET /health.
ENTRYPOINT ["dotnet", "Widgt.Server.dll"]
