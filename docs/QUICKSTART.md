# Quick Start

1. Run `docker compose up --build -d`
2. Open http://localhost:5050 (Web Portal) and http://localhost:5050/swagger (API Docs)
3. RabbitMQ UI: http://localhost:15672 (guest / guest)


## Demo Accounts
- Admin: `admin@support.vn` / `Admin@123`
- Agent: `lan.agent@support.vn` / `Agent@123`
- Customer: `khachhang@gmail.com` / `Customer@123`


## Useful Docker Commands
- View logs: `docker compose logs -f chat-api chat-history-worker`
- Rebuild stack: `docker compose up --build -d`
- Stop stack: `docker compose down`


## Health Check
- API Health: `GET http://localhost:5050/health`

<!-- Quickstart verified -->

## Testing
- Run all 78 unit tests: `dotnet test SupportChatSystem.slnx -c Release`

