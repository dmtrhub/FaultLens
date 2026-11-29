FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["FaultLens.slnx", "./"]
COPY ["src/FaultLens.Domain/FaultLens.Domain.csproj", "src/FaultLens.Domain/"]
COPY ["src/FaultLens.Application/FaultLens.Application.csproj", "src/FaultLens.Application/"]
COPY ["src/FaultLens.Infrastructure/FaultLens.Infrastructure.csproj", "src/FaultLens.Infrastructure/"]
COPY ["src/FaultLens.Api/FaultLens.Api.csproj", "src/FaultLens.Api/"]
COPY ["src/FaultLens.Worker/FaultLens.Worker.csproj", "src/FaultLens.Worker/"]
COPY ["tests/FaultLens.IntegrationTests/FaultLens.IntegrationTests.csproj", "tests/FaultLens.IntegrationTests/"]
COPY ["tests/FaultLens.UnitTests/FaultLens.UnitTests.csproj", "tests/FaultLens.UnitTests/"]

RUN dotnet restore "src/FaultLens.Api/FaultLens.Api.csproj"

COPY . .
WORKDIR "/src/src/FaultLens.Api"
RUN dotnet publish "FaultLens.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "FaultLens.Api.dll"]