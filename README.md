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
| `POST` | `/auth/register` | Đăng ký tài khoản `Customer` mới, trả về JWT `AccessToken` và thông tin user (`201`/`400`/`409`). |
| `POST` | `/auth/login` | Đăng nhập bằng email & mật khẩu, trả về JWT `AccessToken` (`200`/`401`). |
| `GET` | `/auth/me` | Trả về thông tin tài khoản hiện tại từ JWT (`[Authorize]`). |
| `GET` | `/auth/agents` | Danh sách nhân viên (`Agent`/`Admin`) kèm số phiên đang xử lý. |
| `GET` | `/stats/overview` | Thống kê toàn hệ thống (số phiên `Waiting`/`Active`/`Closed`, tổng tin nhắn, thời gian phản hồi trung bình, điểm CSAT trung bình, số nhân viên online). |
| `POST` | `/conversations` | Tạo phiên hỗ trợ mới (trạng thái `Waiting`, hỗ trợ `category`, `priority`). |
| `GET` | `/conversations?status=&mine=` | Danh sách phiên hỗ trợ (lọc theo `Waiting`, `Active`, `Closed`; `mine=true` lọc theo khách hàng từ JWT). |
| `GET` | `/conversations/{id}` | Chi tiết một phiên hỗ trợ. |
| `POST` | `/conversations/{id}/join` | Nhân viên tham gia phiên (`Waiting` -> `Active`). |
| `POST` | `/conversations/{id}/messages` | Gửi tin nhắn qua REST (broadcast SignalR + publish RabbitMQ). |
| `GET` | `/conversations/{id}/messages` | Tra cứu lịch sử tin nhắn đã được `HistoryWorker` lưu trong PostgreSQL. |
| `POST` | `/conversations/{id}/close` | Đóng phiên (`Closed`), phát sự kiện `ConversationClosedEvent` vào RabbitMQ và SignalR. |
| `POST` | `/conversations/{id}/rate` | Đánh giá CSAT (`1..5` sao + nhận xét) cho phiên đã `Closed` và broadcast `ConversationUpdated`. |
| `GET` | `/conversations/{id}/summary` | Thống kê hội thoại (tổng tin nhắn, thời gian phản hồi đầu tiên, thời lượng phiên). |
| `GET` | `/conversations/{id}/events` | Audit log các sự kiện đã được `HistoryWorker` xử lý. |

### Tài khoản Demo (tự động seed khi khởi tạo DB)

| Vai trò | Email | Mật khẩu | Phòng ban |
| :--- | :--- | :--- | :--- |
| `Admin` | `admin@support.vn` | `Admin@123` | Operations |
| `Agent` | `lan.agent@support.vn` | `Agent@123` | Orders & Billing |
| `Agent` | `minh.agent@support.vn` | `Agent@123` | Technical Support |
| `Customer` | `khachhang@gmail.com` | `Customer@123` | — |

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
