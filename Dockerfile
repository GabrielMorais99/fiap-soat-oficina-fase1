# syntax=docker/dockerfile:1

# Etapa de build: restaura e publica com o SDK.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Oficina.Api/Oficina.Api.csproj src/Oficina.Api/
COPY src/Oficina.Aplicacao/Oficina.Aplicacao.csproj src/Oficina.Aplicacao/
COPY src/Oficina.Dominio/Oficina.Dominio.csproj src/Oficina.Dominio/
COPY src/Oficina.Infraestrutura/Oficina.Infraestrutura.csproj src/Oficina.Infraestrutura/
RUN dotnet restore src/Oficina.Api/Oficina.Api.csproj
COPY src/ src/
RUN dotnet publish src/Oficina.Api/Oficina.Api.csproj -c Release --no-restore -o /app /p:UseAppHost=false

# Etapa final: só o runtime ASP.NET, sem SDK, rodando como usuário sem privilégios.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG VERSAO=dev
LABEL org.opencontainers.image.title="oficina-api" \
      org.opencontainers.image.description="API da oficina mecânica - FIAP SOAT" \
      org.opencontainers.image.source="https://github.com/GabrielMorais99/fiap-soat-oficina-fase1" \
      org.opencontainers.image.version="${VERSAO}"
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_gcServer=0
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Oficina.Api.dll"]
