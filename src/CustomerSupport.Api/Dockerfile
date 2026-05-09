FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY *.sln ./
COPY src/CustomerSupport.Api/*.csproj src/CustomerSupport.Api/
COPY src/CustomerSupport.Core/*.csproj src/CustomerSupport.Core/
RUN dotnet restore src/CustomerSupport.Api/CustomerSupport.Api.csproj

COPY . .
RUN dotnet publish src/CustomerSupport.Api/CustomerSupport.Api.csproj \
    -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "CustomerSupport.Api.dll"]
