# Etapa 1: Compilacion con el SDK de .NET 10 (Build Context: raiz del repositorio Proyecto_AO)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copiar proyectos y restaurar dependencias
COPY ["AO.Core/AO.Core.csproj", "AO.Core/"]
COPY ["AO.Server/AO.Server.csproj", "AO.Server/"]
RUN dotnet restore "AO.Server/AO.Server.csproj"

# Copiar codigo fuente de ambos proyectos y publicar
COPY ["AO.Core/", "AO.Core/"]
COPY ["AO.Server/", "AO.Server/"]
WORKDIR /src/AO.Server
# Nunca incluir la configuracion de desarrollo en la imagen de produccion
RUN dotnet publish "AO.Server.csproj" -c Release -o /app/publish /p:UseAppHost=false \
    && rm -f /app/publish/appsettings.Development.json

# Etapa 2: Imagen ligera de ejecucion
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production
ENV DOTNET_gcServer=0

EXPOSE 8080

# Npgsql/Supabase requiere TLS y libs GSSAPI para conexiones seguras
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Render inyecta PORT; si no existe, se usa 8080
ENTRYPOINT ["sh", "-c", "export ASPNETCORE_URLS=\"http://+:${PORT:-8080}\"; exec dotnet AO.Server.dll"]