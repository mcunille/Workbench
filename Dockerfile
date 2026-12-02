FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Workbench.Api/Workbench.Api.csproj ./
RUN dotnet restore Workbench.Api.csproj
COPY src/Workbench.Api/*.cs ./
COPY src/Workbench.Api/Migrations/*.cs ./Migrations/
RUN dotnet publish Workbench.Api.csproj --no-restore --configuration Release --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Workbench.Api.dll"]
