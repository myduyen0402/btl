# Job Portal – Quản lý việc làm trực tuyến
Bài tập lớn Phát triển phần mềm hướng dịch vụ, đề tài 14. ASP.NET Core (.NET 8), Dapper, SQL Server, AngularJS 1.8.2 (chạy cục bộ). Ba lớp chức năng API – BLL – DAL, với Model dùng chung.

## Cấu trúc mã nguồn
- `API/`: Controllers, xác thực HTTP, Swagger, giao diện.
- `BLL/`: use case, xử lý nghiệp vụ, xác thực tài khoản, Excel, thông báo và tác vụ nền.
- `DAL/`: repository/interface truy cập dữ liệu Dapper, transaction SQL, CV lưu kín, Redis, MailHog.
- `Model/`: model/DTO dùng chung, không phải tầng xử lý riêng.
- `database/`: schema, seed mẫu và migration bổ sung.
- `tests/`, `docs/`: kiểm thử và tài liệu.

Xem [giải thích kiến trúc](docs/Architecture-3-Layers.md).

## Chạy bản mới riêng bằng Docker Desktop
Bản này dùng project Compose `jobportal-3layers`, database `JobPortalDb_3Layers`, volume và cổng khác bản cũ. Không sao chép file `.env` của bản cũ.
1. Mở Docker Desktop (Linux containers).
2. Mở thư mục dự án mới trong VS Code, mở Terminal PowerShell.
3. `Copy-Item .env.example .env`, đặt hai mật khẩu SQL khác nhau (ít nhất 16 ký tự theo tập ký tự trong file mẫu). Tạo khóa JWT base64 bằng công cụ tạo ngẫu nhiên an toàn hoặc PowerShell:
   ```powershell
   $bytes = New-Object byte[] 32
   $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
   $rng.GetBytes($bytes)
   [Convert]::ToBase64String($bytes)
   $rng.Dispose()
   ```
   Điền khóa vào `.env`, không chia sẻ hoặc commit file này.
4. Chạy:
   ```powershell
   docker compose config --quiet
   docker compose up -d --build
   docker compose ps -a
   ```
- Website: http://localhost:5285/
- Swagger: http://localhost:5285/swagger/index.html
- MailHog: http://localhost:8125
- Health: http://localhost:5285/health/ready
- Dừng riêng bản mới: `docker compose down` (không dùng `-v`).

## Chạy native bằng SQL Server trên Windows
Tạo **database mới** bằng cách chạy lần lượt `database/01_schema.sql`, `database/03_application_exports.sql`, `database/02_seed.sql` qua SSMS. Kiểm tra tên database trong script là `JobPortalDb_3Layers`, không chạy seed vào database có dữ liệu. CV mặc định lưu trong thư mục riêng `%LOCALAPPDATA%\JobPortal-3Layers\private-resumes`.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet restore JobPortal.sln
dotnet run --project API/API.csproj -- --urls http://localhost:5282
```
- Website: http://localhost:5282/
- Swagger: http://localhost:5282/swagger/index.html
- Kiểm tra SQL: http://localhost:5282/health/ready
- Redis không cấu hình mặc định: SQL fallback; không yêu cầu Redis khi chạy native.
- Tài khoản seed có hash mẫu không dùng đăng nhập; đăng ký Candidate/Recruiter hoặc tạo Admin có kiểm soát trong database demo.

## Kiểm thử
```powershell
Remove-Item Env:JOBPORTAL_TEST_SQL -ErrorAction SilentlyContinue
Remove-Item Env:JOBPORTAL_TEST_REDIS -ErrorAction SilentlyContinue
dotnet test JobPortal.sln
```
Các kiểm thử SQL/Redis chỉ chạy khi cấu hình dữ liệu thử riêng; không dùng database chính. [Postman](docs/postman/), [quy trình tuyển dụng](docs/Recruiting-Workflow.md), [CV](docs/CV-Management.md), [xuất Excel](docs/Application-Exports.md), [hồ sơ ứng tuyển của nhà tuyển dụng](docs/Recruiter-Applications.md), [Master Plan](Masterplan.xlsx). Không commit mật khẩu, khóa JWT, tệp CV thật, log hoặc file build.
