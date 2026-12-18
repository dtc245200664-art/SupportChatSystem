FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/Chat.Contracts/Chat.Contracts.csproj src/Chat.Contracts/
COPY src/Chat.Infrastructure/Chat.Infrastructure.csproj src/Chat.Infrastructure/
COPY src/Chat.Api/Chat.Api.csproj src/Chat.Api/
RUN dotnet restore src/Chat.Api/Chat.Api.csproj

COPY src/Chat.Contracts/ src/Chat.Contracts/
COPY src/Chat.Infrastructure/ src/Chat.Infrastructure/
COPY src/Chat.Api/ src/Chat.Api/
RUN dotnet publish src/Chat.Api/Chat.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Chat.Api.dll"]
