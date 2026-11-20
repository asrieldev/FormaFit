FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY FormaFit.sln ./
COPY FormaFit.Api/FormaFit.Api.csproj FormaFit.Api/
COPY FormaFit.Tests/FormaFit.Tests.csproj FormaFit.Tests/
RUN dotnet restore FormaFit.sln
COPY . .
RUN dotnet publish FormaFit.Api/FormaFit.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "FormaFit.Api.dll"]
