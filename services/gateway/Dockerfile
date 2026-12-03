FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["services/gateway/Financas.Gateway.csproj", "services/gateway/"]
RUN dotnet restore "services/gateway/Financas.Gateway.csproj"
COPY services/gateway/ services/gateway/
RUN dotnet publish "services/gateway/Financas.Gateway.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
ENTRYPOINT ["dotnet", "Financas.Gateway.dll"]
