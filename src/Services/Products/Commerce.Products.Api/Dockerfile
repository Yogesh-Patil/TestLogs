FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/BuildingBlocks/Commerce.ServiceDefaults/Commerce.ServiceDefaults.csproj src/BuildingBlocks/Commerce.ServiceDefaults/
COPY src/Contracts/Commerce.Contracts/Commerce.Contracts.csproj src/Contracts/Commerce.Contracts/
COPY src/Services/Products/Commerce.Products.Api/Commerce.Products.Api.csproj src/Services/Products/Commerce.Products.Api/
RUN dotnet restore src/Services/Products/Commerce.Products.Api/Commerce.Products.Api.csproj

COPY src/BuildingBlocks/Commerce.ServiceDefaults/ src/BuildingBlocks/Commerce.ServiceDefaults/
COPY src/Contracts/Commerce.Contracts/ src/Contracts/Commerce.Contracts/
COPY src/Services/Products/Commerce.Products.Api/ src/Services/Products/Commerce.Products.Api/
RUN dotnet publish src/Services/Products/Commerce.Products.Api/Commerce.Products.Api.csproj -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Commerce.Products.Api.dll"]
