FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/Chat.Contracts/Chat.Contracts.csproj src/Chat.Contracts/
COPY src/Chat.Infrastructure/Chat.Infrastructure.csproj src/Chat.Infrastructure/
COPY src/Chat.HistoryWorker/Chat.HistoryWorker.csproj src/Chat.HistoryWorker/
RUN dotnet restore src/Chat.HistoryWorker/Chat.HistoryWorker.csproj

COPY src/Chat.Contracts/ src/Chat.Contracts/
COPY src/Chat.Infrastructure/ src/Chat.Infrastructure/
COPY src/Chat.HistoryWorker/ src/Chat.HistoryWorker/
RUN dotnet publish src/Chat.HistoryWorker/Chat.HistoryWorker.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Chat.HistoryWorker.dll"]
