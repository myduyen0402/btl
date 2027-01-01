# Chạy thử riêng bằng Docker Compose
Cần Docker Desktop ở chế độ Linux containers. Làm theo README, tạo file `.env` mới từ `.env.example` với mật khẩu và khóa JWT riêng. Không chia sẻ `.env`.

```powershell
docker compose config --quiet
docker compose up -d --build
docker compose ps -a
.\tests\Verify-Compose.ps1
```
Project `jobportal-3layers` sử dụng volume mới `jobportal-3layers_demo-sql` và `jobportal-3layers_demo-cv`; SQL không mở cổng ra host. Schema và migration bổ sung được áp dụng trước seed; seed chỉ chạy khi bảng Users trống. Redis phục vụ cache danh mục, lỗi Redis dùng SQL fallback. API dùng người dùng SQL ứng dụng, không dùng sa.

- Website http://localhost:5285/
- Swagger http://localhost:5285/swagger/index.html
- MailHog http://localhost:8125/ (email demo)
- `docker compose down` dừng riêng project và giữ volume. Không dùng `-v` nếu muốn giữ dữ liệu.
