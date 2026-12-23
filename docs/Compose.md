# Job Portal chạy thử bằng Compose

Đây là môi trường demo Linux riêng, không kết nối SQL Server Windows. Cần Docker Desktop chạy Linux containers và Docker Compose. Sao chép `.env.example` thành `.env`, tự đặt hai mật khẩu SQL khác nhau, ít nhất 16 ký tự (chữ hoa/thường, số, ký hiệu) và một khóa JWT base64 từ 32 byte ngẫu nhiên. Không đưa `.env` lên GitHub. Dùng bộ ký tự trong tệp mẫu; không dùng dấu nháy, dấu chấm phẩy, dấu đô la hay khoảng trắng.

```powershell
docker compose config --quiet
docker compose up -d --build
docker compose ps -a
```

SQL tạo database riêng trên volume `demo-sql`; script chỉ seed khi bảng Users trống. API dùng tài khoản riêng, không dùng sa. Nếu đổi biến mật khẩu quản trị SQL cho volume đã có dữ liệu, phải quản lý/thay mật khẩu trong SQL trước. Redis được dựng để dùng cho phần cache, chưa được ứng dụng sử dụng ở giai đoạn này.

- Swagger: http://localhost:5185/swagger/index.html
- Hộp thư MailHog giả lập: http://localhost:8025
- Kiểm tra: Swagger mở, `GET /api/jobs?pageSize=1` trả 200 và có items; kiểm thử đăng ký bằng địa chỉ giả rồi thấy email trong MailHog.
- `docker compose down` dừng các dịch vụ và giữ volume. Đừng thêm `-v` nếu muốn giữ dữ liệu của môi trường Compose.


## Máy Windows đã kiểm thử

Bản demo hiện dùng tệp môi trường riêng tại %LOCALAPPDATA%\JobPortal\Compose\demo.env. Không chia sẻ nội dung tệp. Khi cần khởi động lại, mở Docker Desktop trước, rồi trong thư mục JobPortal chạy:

```powershell
docker --context desktop-linux compose --env-file "$env:LOCALAPPDATA\JobPortal\Compose\demo.env" up -d
.\tests\Verify-Compose.ps1
```

SQL Server chỉ lắng nghe trong mạng Docker. Kết quả kiểm tra: khởi tạo SQL thoát mã 0, Redis trả PONG, Swagger và health/ready trả 200, MailHog truy cập được. Redis mới chạy như một dịch vụ; chức năng cache sử dụng Redis vẫn thuộc mốc sau.
