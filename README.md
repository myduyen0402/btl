# Job Portal – Quản lý việc làm trực tuyến

Bài tập lớn Phát triển phần mềm hướng dịch vụ, đề tài 14. ASP.NET Core (.NET 8), SQL Server, Dapper, bốn tầng; giao diện AngularJS 1.8.2 (đóng gói cục bộ, không cần CDN).

## Tiến độ xác minh ngày 24/12/2026

- **26/46 mục (56,5%)** theo Master Plan; hoàn thành 6.2–6.4 và 7.1–7.3.
- Nền tảng: JWT/refresh/logout, quên mật khẩu, ba vai trò, quản lý công ty, tin tuyển dụng, quy trình duyệt/từ chối/đóng tin; lưu PDF/DOCX CV ngoài webroot theo quyền chủ hồ sơ.
- 6.2: Redis danh mục ngành nghề/kỹ năng, fallback SQL khi Redis không cấu hình hoặc không kết nối; quản trị danh mục, mẫu Excel, xem trước/nhập và kết quả từng dòng.
- 6.3: đăng nhập/đăng ký, tìm/lọc/sắp xếp/phân trang, chi tiết tin; khách không xem được tin chưa công khai/đóng/hết hạn; đúng nhà tuyển dụng hoặc Admin vẫn xem được.
- 6.4: giao diện nhà tuyển dụng tạo/sửa/gửi duyệt/đóng tin; Admin xem, phê duyệt/từ chối, quản trị danh mục.
- 7.1: hồ sơ ứng viên, học vấn/kinh nghiệm/kỹ năng, quyền đọc của nhà tuyển dụng theo ứng tuyển; audit không ghi dữ liệu cá nhân.
- 7.2: tải PDF/DOCX kiểm tra nội dung, tối đa 5 MiB và 5 CV, đặt tên/mặc định, tải về, xóa mềm và giữ CV cho đơn đã nộp. Có mẫu CV Word trống.
- 7.3: ứng viên chọn CV, thư giới thiệu tùy chọn, nộp đơn ở trạng thái Applied; chống nộp trùng 409, lịch sử ban đầu, thông báo/email MailHog, xem danh sách đơn của mình.
- 8.1: quy tắc chuyển trạng thái, RowVer chống xung đột, lịch sử, audit, thông báo, rút đơn và hủy lịch/offer liên quan. Nhà tuyển dụng tiếp nhận/loại đơn thuộc công ty; lịch/offer phải dùng nghiệp vụ riêng 9.x.
- 8.2: tải đúng CV liên kết với đơn theo quyền công ty, giữ CV gốc sau xóa mềm và đổi mặc định; ứng viên chỉ tải CV đang hoạt động của mình, Admin có quyền đọc; audit từng lượt tải hoặc thiếu tệp, không ghi đường dẫn.
- Tiếp theo 8.3 xuất Excel ứng viên, hoàn thiện UI hồ sơ/đơn; còn UI quản lý đơn nhà tuyển dụng, phỏng vấn, offer, gợi ý và dashboard.

Kiểm thử: bản tích hợp 24/12 biên dịch không lỗi; xUnit **71 đạt, 8 SQL test Windows bỏ qua** khi không cấu hình SQL Express, bao gồm 1 test Redis chạy thật. Riêng kiểm thử HTTP trên SQL/Redis Docker biệt lập xác nhận import/retire/cache, JWT, ownership, duyệt/từ chối/đóng và chi tiết tin; Edge headless mobile 390px thao tác thật đăng tin, duyệt, nhập Excel, tìm và xem tin; hồ sơ 7.1 lưu/tải lại và bảo vệ quyền truy cập, đã kiểm tra bằng HTTP và Edge thật. Riêng 7.2–7.3 kiểm thử PDF/DOCX, quyền và giới hạn CV, nộp đồng thời đúng một 201/một 409, SQL history/audit/notifications, email MailHog và luồng ứng viên trên Edge thật. 8.1 kiểm thử HTTP/SQL đồng thời đúng một 200/một 409, lịch sử/notification/audit duy nhất, quyền truy cập và rút đơn; Edge 390px đã kiểm tra giao diện. 8.2 kiểm chứng API thật trên SQL Docker biệt lập: tải đúng byte CV gốc dù xóa mềm/đổi mặc định; phân quyền 401/403/404, hai lần tải hai audit, Admin/ứng viên, thiếu file 404 ghi audit lỗi riêng, không lộ path. Không phải kết quả chạy lại 8 SQL tests Windows. Bộ Compose đầy đủ API container chưa được chạy lại; môi trường thử là SQL/Redis container riêng + API native.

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
- [Hồ sơ ứng viên](docs/Applicant-Profile.md), [CV an toàn](docs/CV-Management.md), [Nộp đơn](docs/Applications-Submit.md).
- [Hướng dẫn Redis/Excel](docs/Catalogue-Excel-Redis.md)
- [Giao diện và kết quả kiểm thử tuần 3](docs/Week3-UI.md)
- [JWT](docs/Auth-JWT.md), [CV](docs/CV.md), [Workflow](docs/Recruiting-Workflow.md), [Postman](docs/postman/JobPortal-NV-TV-01.postman_collection.json).
- Báo cáo, sơ đồ và Master Plan nằm trong thư mục bàn giao hoặc repository.
- `dotnet test JobPortal.sln` chạy bộ tự động. Không đặt `JOBPORTAL_TEST_SQL` vào database chính. Các bài SQL yêu cầu database thử riêng; `JOBPORTAL_TEST_REDIS` chỉ được đặt vào Redis test loopback riêng.
- Không đưa database thật, CV, mật khẩu, khóa JWT hoặc tệp build lên GitHub.
