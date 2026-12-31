# Job Portal – Quản lý việc làm trực tuyến

Bài tập lớn Phát triển phần mềm hướng dịch vụ, đề tài 14. ASP.NET Core (.NET 8), SQL Server, Dapper, bốn tầng; giao diện AngularJS 1.8.2 (đóng gói cục bộ, không cần CDN).

## Chạy trên Windows (Visual Studio Code)

Mở thư mục `Documents\JobPortal` trong VS Code. Với SQL Server cục bộ đang chạy và database `JobPortalDb` đã có, mở Terminal PowerShell:
```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project src/JobPortal.Api -- --urls http://localhost:5182
```
- Website: http://localhost:5182/
- Swagger: http://localhost:5182/swagger/index.html
- Kiểm tra SQL: http://localhost:5182/health/ready (200 là sẵn sàng)
- Redis không cấu hình trong chạy native mặc định: API đọc SQL trực tiếp; không cần cài Redis để xem website.

Lần đầu tạo database demo mới, chạy `database/01_schema.sql` rồi `database/02_seed.sql` khi bảng Users rỗng. **Không chạy lại seed vào database đang dùng.** Mật khẩu hash dùng chung của seed không thể đăng nhập; đăng ký Candidate/Recruiter bằng UI hoặc API; Admin phải cấp có kiểm soát trong môi trường demo, không tự chọn vai trò Admin khi đăng ký.

## Docker Compose

Xem [hướng dẫn Compose](docs/Compose.md). Tạo `.env` từ `.env.example` với mật khẩu SQL và JWT riêng, không commit; chạy `docker compose up -d --build` trong thư mục dự án. Website http://localhost:5185/, Swagger http://localhost:5185/swagger/index.html, MailHog http://localhost:8025. Redis dùng mạng nội bộ Compose. Không xóa volume nếu cần giữ dữ liệu.

## Tài liệu và kiểm thử

- [Quy trình đơn ứng tuyển 8.1](docs/Application-Intake.md), [Postman 8.1](docs/postman/JobPortal-Application-Intake.postman_collection.json).
- [Hồ sơ ứng viên](docs/Applicant-Profile.md), [CV an toàn](docs/CV-Management.md), [Nộp đơn](docs/Applications-Submit.md), [Quyền tải CV](docs/Resume-Access.md).
- [Hướng dẫn Redis/Excel](docs/Catalogue-Excel-Redis.md)
- [Giao diện và kết quả kiểm thử tuần 3](docs/Week3-UI.md)
- [JWT](docs/Auth-JWT.md), [CV](docs/CV.md), [Workflow](docs/Recruiting-Workflow.md), [Postman](docs/postman/JobPortal-NV-TV-01.postman_collection.json).
- [Master Plan](Masterplan.xlsx); báo cáo và sơ đồ nằm trong thư mục bàn giao hoặc repository.
- `dotnet test JobPortal.sln` chạy bộ tự động. Không đặt `JOBPORTAL_TEST_SQL` vào database chính. Các bài SQL yêu cầu database thử riêng; `JOBPORTAL_TEST_REDIS` chỉ được đặt vào Redis test loopback riêng.
- Không đưa database thật, CV, mật khẩu, khóa JWT hoặc tệp build lên GitHub.
