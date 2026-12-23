# Etapa 1: Compilacion con el SDK de .NET 10 (Build Context: raiz Proyecto_AO)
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
RUN dotnet publish "AO.Server.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Etapa 2: Imagen ligera de ejecucion
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV DOTNET_gcServer=0
ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "AO.Server.dll"]
