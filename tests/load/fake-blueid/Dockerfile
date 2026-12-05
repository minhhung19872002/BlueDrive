# Build context: repository root. The test BlueID of the load-test stack only (deploy/docker-compose.perf.yml) — never a production image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY tests/BlueDrive.FakeBlueId/ tests/BlueDrive.FakeBlueId/
COPY tests/load/fake-blueid/ tests/load/fake-blueid/
RUN dotnet publish tests/load/fake-blueid/FakeBlueId.Server.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "fake-blueid.dll"]
