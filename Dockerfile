FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY SagaFlow.sln ./
COPY src/SagaFlow.Domain/SagaFlow.Domain.csproj src/SagaFlow.Domain/
COPY src/SagaFlow.Application/SagaFlow.Application.csproj src/SagaFlow.Application/
COPY src/SagaFlow.Infrastructure/SagaFlow.Infrastructure.csproj src/SagaFlow.Infrastructure/
COPY src/SagaFlow.Api/SagaFlow.Api.csproj src/SagaFlow.Api/
COPY tests/SagaFlow.UnitTests/SagaFlow.UnitTests.csproj tests/SagaFlow.UnitTests/
COPY tests/SagaFlow.IntegrationTests/SagaFlow.IntegrationTests.csproj tests/SagaFlow.IntegrationTests/

RUN dotnet restore SagaFlow.sln

COPY . .
RUN dotnet publish src/SagaFlow.Api/SagaFlow.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
ENV ConnectionStrings__SagaFlow="Data Source=/data/sagaflow.db"
EXPOSE 8080
ENTRYPOINT ["dotnet", "SagaFlow.Api.dll"]
