# SupportChatSystem (v2.0 Enterprise Edition)

Hệ thống chat hỗ trợ trực tuyến thời gian thực chuẩn doanh nghiệp xây dựng bằng **.NET 10**, **SignalR**, **RabbitMQ**, **Background Worker**, **PostgreSQL**, **Swagger/OpenAPI** và **Docker Compose** (Đề tài 16).

## Kiến trúc hệ thống

```text
Customer Client <---> SignalR Hub (/hubs/chat) <---> Agent / Admin Portal
                             |
                             v
                       Chat.Api (REST + Hub + Swagger) ----> PostgreSQL (conversations, users, conversation_notes)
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

- **Luồng Realtime:** Tin nhắn và thay đổi trạng thái phiên được `Chat.Api` phát ngay tới nhóm SignalR (`conversation:{id}`) mà không chờ ghi database.
- **Luồng Hậu kỳ (Async):** `Chat.Api` publish sự kiện (`ConversationCreatedEvent`, `AgentJoinedEvent`, `MessageSentEvent`, `ConversationClosedEvent`, `ConversationTransferredEvent`, `ConversationReopenedEvent`) vào RabbitMQ Topic Exchange `support.chat.events`.
- **History Worker:** Tiêu thụ `support.chat.history.queue` với cơ chế idempotent theo `EventId` / `MessageId`, lưu tin nhắn, đồng bộ trạng thái chuyển giao/mở lại phiên, cập nhật thống kê hội thoại (`MessageCount`, `FirstAgentReplyAt`, `LastMessageAt`) và ghi audit log; message lỗi được nack chuyển sang Dead Letter Queue (`support.chat.history.dlq`).

## Tính năng v2.0 Enterprise Edition

- **Swagger / OpenAPI (`/swagger`):** Tài liệu tương tác cho toàn bộ REST API (`SupportChatSystem API v2.0`) kèm xác thực JWT Bearer, hoạt động ở cả Development và Production.
- **Xác thực JWT & Phân quyền RBAC:** Đăng nhập/đăng ký với 3 vai trò (`Admin`, `Agent`, `Customer`) và giao diện Portal phân vai trò.
- **Internal Agent Notes:** Ghi chú nội bộ theo từng phiên hỗ trợ (`conversation_notes`), chỉ `Agent` và `Admin` được phép xem/thêm (trả `403` với `Customer`).
- **Ticket Transfer & Reopen:** Chuyển giao phiên `Active` sang nhân viên khác và mở lại phiên `Closed` kèm phát sự kiện RabbitMQ, broadcast SignalR và ghi audit log idempotent.
- **Search & Filter nâng cao:** Tìm kiếm theo từ khóa (`q` khớp không phân biệt hoa thường trên `CustomerName`, `CustomerId`, `Subject`, `AgentName`, `Id` prefix) kết hợp lọc `status`, `category`, `priority`, `mine`.
- **Transcript Export (`.txt` / `.json`):** Xuất toàn bộ biên bản hội thoại dạng file văn bản tải xuống (`text/plain; charset=utf-8`) hoặc gói JSON đầy đủ (`conversation`, `summary`, `messages`).
- **Admin Agent Management:** Quản trị viên tạo nhanh tài khoản `Agent` mới kèm phòng ban, kiểm tra độ mạnh mật khẩu (`400`) và trùng email (`409`), xem danh sách toàn bộ người dùng.
- **CSAT & Company Overview:** Đánh giá 1–5 sao kèm nhận xét cho phiên `Closed` và dashboard thống kê toàn hệ thống theo thời gian thực.

## Cấu trúc dự án

| Project | Vai trò |
| :--- | :--- |
| `src/Chat.Contracts` | DTOs, trạng thái phiên (`Waiting`, `Active`, `Closed`), Integration Events và hằng số topology RabbitMQ. |
| `src/Chat.Infrastructure` | `ChatDbContext` (EF Core + PostgreSQL gồm `conversations`, `messages`, `event_logs`, `users`, `conversation_notes`), Entities, Mapping và khai báo Exchange/Queue/DLQ RabbitMQ. |
| `src/Chat.Api` | Minimal API + Swagger (`/swagger`) + SignalR Hub (`/hubs/chat`) + RabbitMQ Publisher + Enterprise Support Portal (`wwwroot/`). |
| `src/Chat.HistoryWorker` | Worker Service tiêu thụ sự kiện RabbitMQ, lưu lịch sử tin nhắn, xử lý transfer/reopen và cập nhật thống kê vào PostgreSQL. |
| `src/Chat.Client` | Console E2E client kết hợp `HttpClient` + `SignalR Client` kiểm thử toàn bộ vòng đời phiên chat, ghi chú nội bộ, tìm kiếm và xuất transcript. |
| `tests/Chat.Tests` | Bộ **78 bài kiểm thử xUnit** bao phủ Auth/RBAC, Conversation lifecycle, Internal Notes, Transfer/Reopen, Search/Filter, Transcript Export, Admin Agent Management và HistoryWorker idempotency. |

## REST API & SignalR Hub

### REST Endpoints

| Method | Endpoint | Mô tả |
| :--- | :--- | :--- |
| `GET` | `/health` | Kiểm tra trạng thái dịch vụ `Chat.Api`. |
| `GET` | `/swagger` | Giao diện Swagger UI (OpenAPI v2.0 + JWT Bearer). |
| `POST` | `/auth/register` | Đăng ký tài khoản `Customer` mới, trả về JWT `AccessToken` và thông tin user (`201`/`400`/`409`). |
| `POST` | `/auth/login` | Đăng nhập bằng email & mật khẩu, trả về JWT `AccessToken` (`200`/`401`). |
| `GET` | `/auth/me` | Trả về thông tin tài khoản hiện tại từ JWT (`[Authorize]`). |
| `GET` | `/auth/agents` | Danh sách nhân viên (`Agent`/`Admin`) kèm số phiên đang xử lý. |
| `POST` | `/admin/agents` | `[Admin]` Tạo tài khoản `Agent` mới (`{ email, fullName, password, department? }`) (`201`/`400`/`409`). |
| `GET` | `/admin/users` | `[Admin]` Danh sách toàn bộ người dùng trong hệ thống (`200`). |
| `GET` | `/stats/overview` | Thống kê toàn hệ thống (số phiên `Waiting`/`Active`/`Closed`, tổng tin nhắn, thời gian phản hồi trung bình, điểm CSAT trung bình, số nhân viên online). |
| `POST` | `/conversations` | Tạo phiên hỗ trợ mới (trạng thái `Waiting`, hỗ trợ `category`, `priority`). |
| `GET` | `/conversations?status=&q=&category=&priority=&mine=` | Tìm kiếm và lọc danh sách phiên hỗ trợ theo trạng thái, từ khóa `q`, danh mục, độ ưu tiên và cờ `mine=true`. |
| `GET` | `/conversations/{id}` | Chi tiết một phiên hỗ trợ. |
| `POST` | `/conversations/{id}/join` | Nhân viên tham gia phiên (`Waiting` -> `Active`). |
| `POST` | `/conversations/{id}/transfer` | Chuyển giao phiên `Active` sang nhân viên khác (`ConversationTransferredEvent` + SignalR `AgentJoined`/`ConversationUpdated`). |
| `POST` | `/conversations/{id}/reopen` | Mở lại phiên `Closed` về `Active` (`ConversationReopenedEvent` + SignalR `ConversationUpdated`). |
| `POST` | `/conversations/{id}/messages` | Gửi tin nhắn qua REST (broadcast SignalR + publish RabbitMQ). |
| `GET` | `/conversations/{id}/messages` | Tra cứu lịch sử tin nhắn đã được `HistoryWorker` lưu trong PostgreSQL. |
| `GET` | `/conversations/{id}/notes` | `[Agent/Admin]` Danh sách ghi chú nội bộ của phiên hỗ trợ (`403` với `Customer`). |
| `POST` | `/conversations/{id}/notes` | `[Agent/Admin]` Thêm ghi chú nội bộ (tối đa 2000 ký tự, tự động lấy thông tin tác giả từ JWT). |
| `GET` | `/conversations/{id}/export?format=txt\|json` | Xuất biên bản hội thoại dạng `.txt` (file đính kèm UTF-8) hoặc `.json` (`conversation`, `summary`, `messages`). |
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

- **Enterprise Support Portal (Customer / Agent / Admin realtime):** `http://localhost:5050`
- **Swagger / OpenAPI UI:** `http://localhost:5050/swagger`
- **RabbitMQ Management UI:** `http://localhost:15672` (`guest` / `guest`)
- **PostgreSQL:** `localhost:5432` (`support_chat` / `postgres` / `postgres`)

### 2. Chạy Console Client kiểm thử E2E

```bash
dotnet run --project src/Chat.Client -- http://localhost:5050
```

### 3. Chạy bộ kiểm thử tự động (78 xUnit tests)

```bash
dotnet test SupportChatSystem.slnx -c Release
```

<!-- .NET 10 | SignalR | RabbitMQ | PostgreSQL | Docker -->
