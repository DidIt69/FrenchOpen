FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/FrenchOpen.Core/FrenchOpen.Core.csproj", "src/FrenchOpen.Core/"]
COPY ["src/FrenchOpen.Infrastructure/FrenchOpen.Infrastructure.csproj", "src/FrenchOpen.Infrastructure/"]
COPY ["src/FrenchOpen.Web/FrenchOpen.Web.csproj", "src/FrenchOpen.Web/"]

RUN dotnet restore "src/FrenchOpen.Web/FrenchOpen.Web.csproj"

COPY . .
WORKDIR "/src/src/FrenchOpen.Web"
RUN dotnet publish "FrenchOpen.Web.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "FrenchOpen.Web.dll"]
