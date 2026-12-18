# SupportChatSystem

Hệ thống chat hỗ trợ trực tuyến thời gian thực xây dựng bằng **.NET 10**, **SignalR**, **RabbitMQ**, **Background Worker**, **PostgreSQL** và **Docker Compose** (Đề tài 16).

## Kiến trúc hệ thống

```text
Customer Client <---> SignalR Hub (/hubs/chat) <---> Agent Client
                             |
                             v
                       Chat.Api (REST + Hub) ----> PostgreSQL (conversations)
                             |
                             v
                   RabbitMQ (support.chat.events)
                        |                  |
                        v                  v
              support.chat.history.queue   DLX -> support.chat.history.dlq
                        |
                        v
                Chat.HistoryWorker ----> PostgreSQL (messages, stats, event_logs)
```

- **Luồng Realtime:** Tin nhắn được `Chat.Api` phát ngay tới nhóm SignalR (`conversation:{id}`) mà không chờ ghi database.
- **Luồng Hậu kỳ (Async):** `Chat.Api` publish sự kiện (`ConversationCreatedEvent`, `AgentJoinedEvent`, `MessageSentEvent`, `ConversationClosedEvent`) vào RabbitMQ Topic Exchange `support.chat.events`.
- **History Worker:** Tiêu thụ `support.chat.history.queue` với cơ chế idempotent theo `EventId` / `MessageId`, lưu tin nhắn, cập nhật thống kê hội thoại (`MessageCount`, `FirstAgentReplyAt`, `LastMessageAt`) và ghi audit log; message lỗi được nack chuyển sang Dead Letter Queue (`support.chat.history.dlq`).

## Cấu trúc dự án

| Project | Vai trò |
| :--- | :--- |
| `src/Chat.Contracts` | DTOs, trạng thái phiên (`Waiting`, `Active`, `Closed`), Integration Events và hằng số topology RabbitMQ. |
| `src/Chat.Infrastructure` | `ChatDbContext` (EF Core + PostgreSQL), Entities, Mapping và khai báo Exchange/Queue/DLQ RabbitMQ. |
| `src/Chat.Api` | Minimal API + SignalR Hub (`/hubs/chat`) + RabbitMQ Publisher + Web UI demo (`wwwroot/index.html`). |
| `src/Chat.HistoryWorker` | Worker Service tiêu thụ sự kiện RabbitMQ, lưu lịch sử tin nhắn và cập nhật thống kê vào PostgreSQL. |
| `src/Chat.Client` | Console E2E client kết hợp `HttpClient` + `SignalR Client` kiểm thử toàn bộ vòng đời phiên chat. |

## REST API & SignalR Hub

### REST Endpoints

| Method | Endpoint | Mô tả |
| :--- | :--- | :--- |
| `GET` | `/health` | Kiểm tra trạng thái dịch vụ `Chat.Api`. |
| `POST` | `/conversations` | Tạo phiên hỗ trợ mới (trạng thái `Waiting`). |
| `GET` | `/conversations?status=` | Danh sách phiên hỗ trợ (lọc theo `Waiting`, `Active`, `Closed`). |
| `GET` | `/conversations/{id}` | Chi tiết một phiên hỗ trợ. |
| `POST` | `/conversations/{id}/join` | Nhân viên tham gia phiên (`Waiting` -> `Active`). |
| `POST` | `/conversations/{id}/messages` | Gửi tin nhắn qua REST (broadcast SignalR + publish RabbitMQ). |
| `GET` | `/conversations/{id}/messages` | Tra cứu lịch sử tin nhắn đã được `HistoryWorker` lưu trong PostgreSQL. |
| `POST` | `/conversations/{id}/close` | Đóng phiên (`Closed`), phát sự kiện `ConversationClosedEvent` vào RabbitMQ và SignalR. |
| `GET` | `/conversations/{id}/summary` | Thống kê hội thoại (tổng tin nhắn, thời gian phản hồi đầu tiên, thời lượng phiên). |
| `GET` | `/conversations/{id}/events` | Audit log các sự kiện đã được `HistoryWorker` xử lý. |

### SignalR Hub (`/hubs/chat`)

- **Client -> Server:** `JoinConversationGroup`, `LeaveConversationGroup`, `AgentJoinConversation`, `SendMessage`, `CloseConversation`.
- **Server -> Client:** `ReceiveMessage`, `AgentJoined`, `ConversationClosed`, `ParticipantJoinedGroup`, `ConversationUpdated`, `Error`.

## Chạy hệ thống

### 1. Chạy toàn bộ stack bằng Docker Compose

```bash
docker compose up --build -d
```

- **Web UI Demo (Customer + Agent realtime):** `http://localhost:5050`
- **RabbitMQ Management UI:** `http://localhost:15672` (`guest` / `guest`)
- **PostgreSQL:** `localhost:5432` (`support_chat` / `postgres` / `postgres`)

### 2. Chạy Console Client kiểm thử E2E

```bash
dotnet run --project src/Chat.Client -- http://localhost:5050
```
