# =============================================================================
#  CareIn — API (.NET 10), build multi-stage (do Nexora).
#  Contexto de build = raiz do repositório:  docker build -t carein-api .
# =============================================================================

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Os .csproj primeiro, sozinhos: enquanto as dependências não mudarem, o restore fica em cache.
COPY global.json Directory.Build.props ./
COPY src/CareIn.Core/CareIn.Core.csproj   src/CareIn.Core/
COPY src/CareIn.Infra/CareIn.Infra.csproj src/CareIn.Infra/
COPY src/CareIn.Api/CareIn.Api.csproj     src/CareIn.Api/
RUN dotnet restore src/CareIn.Api/CareIn.Api.csproj

COPY src/ src/
RUN dotnet publish src/CareIn.Api/CareIn.Api.csproj -c Release -o /app/publish --no-restore

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# A pasta das mídias recebidas, já do usuário `app`: o volume nomeado herda o dono na primeira
# montagem. Sem isto o volume nasce do root e o download de mídia falha (o /health acusa).
RUN mkdir -p /dados/midias && chown app:app /dados/midias

# Usuário sem privilégio, já presente na imagem oficial.
USER app
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

# Sem HEALTHCHECK: a imagem runtime não traz curl. O deploy.sh bate em /health de fora.
ENTRYPOINT ["dotnet", "CareIn.Api.dll"]
