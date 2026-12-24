# Tuần 3 – tích hợp giao diện và danh mục (24/12/2026)

## Phạm vi
- 6.2 dùng Dapper/Redis cache-aside và ClosedXML, tham khảo BanOtoV2 nhưng không sao chép nghiệp vụ. Danh mục active public và Recruiter/Admin, cache TTL 2 phút, đọc SQL khi Redis không hoạt động, invalidate sau commit; nhập Excel xem trước và xác nhận; giữ liên kết kỹ năng ngưng dùng.
- 6.3/6.4 tổ chức UI AngularJS theo tinh thần bài Gateway2, chạy cùng origin API. Không thêm Ocelot/microservices; không dùng dữ liệu giả trong giao diện sản phẩm. Access/refresh token trong bộ nhớ tab, hết trang cần đăng nhập lại. Phân quyền vẫn do backend kiểm tra.
- Public GET /api/jobs/{id} trả chi tiết, kỹ năng, thông tin công ty và alreadyApplied cho chính ứng viên; không trả thông tin người tạo/thuế/mật khẩu. Tin chưa công khai, hết hạn hoặc đóng trả 404 với người ngoài; chủ tin và Admin vẫn xem được.
- UI chưa thực hiện nộp đơn (7.3), phỏng vấn, offer, dashboard. Không trình bày các chức năng đó như đã chạy.

## Kết quả thực tế
- Build tích hợp: 0 warning, 0 error. xUnit 32 pass / 5 skip SQL Windows (tổng 37); bao gồm Redis thật và các test hợp đồng HTTP.
- Docker project riêng, kiểm tra đúng danh tính SQL và quyền DELETE chỉ ở bảng JobSkills. Redis PONG; TTL, miss/hit, import và invalidate sau commit, unrelated key không đổi, tạm dừng Redis và API vẫn trả SQL 200. Xem trước Excel không ghi SQL, báo trùng trong file/đã tồn tại, dòng trống/công thức/quá dài, ghi hai tên hợp lệ và audit; quản trị đổi tên/ngưng danh mục.
- HTTP thực: tài khoản hư cấu đăng nhập; khách/Recruiter ngoài công ty không xem được draft/closed/expired; chủ tin/Admin xem được; người không có quyền quản lý danh mục nhận 401/403; tin duyệt mới xuất hiện, sửa lại chuyển Pending; kỹ năng ngưng dùng không có trong danh mục lựa chọn mới nhưng giữ nguyên link yêu cầu đã có. Ứng viên có đơn hư cấu thấy alreadyApplied=true; khách false.
- Edge headless 390px chạy trang thật: tìm/xem chi tiết; Recruiter đăng và gửi duyệt; Admin phê duyệt, xem trước và xác nhận Excel; khách tìm lại/xem tin vừa duyệt. Không lỗi JS hoặc tràn ngang ở trang tìm việc. Chỉ dùng SQL/Redis riêng, API native, chưa rebuild API container đầy đủ.
- Không có thay đổi vào database chính. Test dữ liệu giả không phải dữ liệu người dùng.

## Chạy
Từ VS Code terminal ở thư mục mã nguồn: `dotnet run --project src/JobPortal.Api -- --urls http://localhost:5182` (Development theo README). Website tại /; Swagger tại /swagger/index.html. Mở SQL Server đang sử dụng đúng database. Nếu muốn Redis native, cấu hình ConnectionStrings__Redis đến địa chỉ test riêng; không dùng Redis lưu dữ liệu riêng tư. Trong Compose, cấu hình Redis đã có.

Khi demo: đăng nhập Recruiter đã có công ty Active, tạo tin; gửi duyệt; đăng nhập Admin, mở Duyệt tuyển dụng và phê duyệt; khách mở lại tìm kiếm. CV/apply, phỏng vấn/offer làm tuần sau. Không chạy seed lại.
