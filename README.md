# Job Portal – Quản lý việc làm trực tuyến

Bài tập lớn Phát triển phần mềm hướng dịch vụ. Phạm vi đề tài số 14: Admin, Nhà tuyển dụng và Ứng viên. Bản này đang phát triển API ASP.NET Core (.NET 8), SQL Server, Dapper, kiến trúc bốn tầng.

## Tiến độ đã xác minh

[Master Plan](Masterplan.xlsx): **18/46 đầu việc (39,1%)**, cập nhật ngày 21/12/2026, hoàn thành các mục đến 20/12.

- Tra cứu việc làm công khai: từ khóa, nhiều kỹ năng, lọc, sắp xếp và phân trang.
- Xác thực API: đăng ký, đăng nhập JWT, refresh, đặt lại mật khẩu, phân quyền.
- Quản trị công ty, hồ sơ công ty của nhà tuyển dụng, duyệt/từ chối/khóa công ty.
- Quản lý tin và kỹ năng; gửi duyệt, duyệt/từ chối, đóng tin; giữ các hồ sơ ứng tuyển đã tồn tại khi đóng tin.
- CV PDF riêng tư: giới hạn 5 MiB, kiểm tra định dạng, lưu ngoài webroot, tải lại theo quyền chủ hồ sơ.
- Swagger, Postman cho NV-TV-01, logging/health check và môi trường Compose có SQL Server, Redis, MailHog.

Bộ kiểm thử ngày 21/12: **28/28 ca đạt** trên môi trường Windows (có SQL thử riêng). Compose đã kiểm tra khởi động, health và API tìm kiếm ở mốc trước; chưa kiểm tra lại toàn bộ workflow mới trên Compose. Redis đã chạy nhưng cache danh mục và nhập Excel (6.2) chưa triển khai. Giao diện web, quy trình ứng tuyển/phỏng vấn/offer và các hạng mục còn lại chưa được hoàn thành.

## Chạy trên Windows

Cần .NET 8 SDK và SQL Server cục bộ. Tạo database demo mới bằng `database/01_schema.sql` rồi `database/02_seed.sql` (chỉ khi Users còn trống). Dữ liệu seed hoàn toàn giả lập, mốc thời gian 13/12/2026; tin hết hạn theo ngày nghiệp vụ. **Không chạy lại seed trên database đã có dữ liệu.** Hash dùng chung trong seed không dùng được để đăng nhập; đăng ký tài khoản thử qua API, quyền Admin chỉ cấp trong môi trường thử riêng theo thiết kế.

Trong thư mục dự án chạy PowerShell:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/JobPortal.Api -- --urls http://localhost:5182
```

Swagger: http://localhost:5182/swagger/index.html

Mặc định dùng Windows Authentication tới SQL Server `localhost`, database `JobPortalDb`. Có thể cấu hình `ConnectionStrings__JobPortal` trong môi trường riêng. Không commit thông tin kết nối có mật khẩu, khóa JWT hoặc CV thật.

## Chạy bằng Docker Compose

Xem [hướng dẫn Compose](docs/Compose.md). Sao chép `.env.example` thành `.env`, đặt mật khẩu SQL demo và khóa JWT ngẫu nhiên riêng, rồi chạy `docker compose up -d --build`. Swagger: http://localhost:5185/swagger/index.html. MailHog: http://localhost:8025. Không xóa volume nếu muốn giữ dữ liệu demo.

## Cấu trúc và tài liệu

- `JobPortal.sln`, `src/`: Api, Application, Domain, Infrastructure.
- `database/`: schema, seed giả lập, bootstrap Compose.
- `tests/`: xUnit và script kiểm tra.
- [Báo cáo](Baocao.docx) · [Sơ đồ Draw.io](docs/diagrams/JobPortal_Diagrams_v2.drawio) · [Master Plan](Masterplan.xlsx).
- [JWT](docs/Auth-JWT.md) · [CV](docs/CV.md) · [Quy trình tuyển dụng](docs/Recruiting-Workflow.md) · [Postman](docs/postman/JobPortal-NV-TV-01.postman_collection.json).

## Kiểm thử

`dotnet test JobPortal.sln` chạy kiểm thử tự động. Các ca tích hợp SQL yêu cầu `JOBPORTAL_TEST_SQL` trỏ tới database thử riêng có tiền tố `JobPortalDb_DotTest_`; không đặt biến trỏ vào database chính. Không chạy test ghi dữ liệu hoặc seed lại database đang sử dụng.

Các dữ liệu, thông tin xác thực bí mật, tệp CV và kết quả build thực tế không được đưa vào repository.
