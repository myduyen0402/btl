# 8.3 Xuất danh sách ứng viên (Excel)

## API

Sau khi đăng nhập Admin hoặc Recruiter, dùng đúng tiền tố vai trò (admin / recruiter):

- POST /api/{role}/jobs/{jobId}/applications/export (không có body): chọn toàn bộ ứng viên của **một tin**, không phải trang hiện tại hay bộ lọc trên màn hình.
- Tối đa 5.000 đơn: 200, nội dung XLSX với tên tệp ung-vien-tin-{jobId}.xlsx. Tin hợp lệ không có đơn vẫn trả workbook chỉ có tiêu đề.
- Trên 5.000: 202, JSON chứa exportId (UUID), jobId, status, requestedAt, completedAt, rowCount. Location trỏ tới tài nguyên trạng thái. Trạng thái ban đầu Queued.
- GET /api/{role}/applications/exports: 100 yêu cầu gần nhất do chính tài khoản tạo và còn quyền với tin hiện tại; không có dữ liệu ứng viên hay đường dẫn CV trong metadata.
- GET /api/{role}/applications/exports/{exportId}: trạng thái (Queued, Processing, Ready, Failed, Denied, Expired).
- GET /api/{role}/applications/exports/{exportId}/download: chỉ trả XLSX khi Ready, còn quyền và chưa hết hạn; 409 nếu chưa sẵn sàng/không khả dụng, 410 nếu hết hạn, 404 nếu không thuộc quyền.
- Candidate không có quyền (403); khách chưa đăng nhập 401. Recruiter chỉ xuất tin thuộc công ty hiện tại, bao gồm tin đóng nhưng chưa xóa. Admin có quyền tin chưa xóa. Mỗi yêu cầu nền thuộc đúng người tạo, không chia sẻ cho đồng nghiệp.

Tệp có đúng sáu cột: Họ tên, Email, Số điện thoại, Kỹ năng, Ngày nộp, Trạng thái.
Mỗi đơn đúng một dòng; kỹ năng gộp với dấu phẩy. Sắp xếp ngày nộp giảm dần, sau đó ID đơn giảm dần. Ngày nộp là **ngày Việt Nam UTC+07:00**, chuyển từ AppliedAt UTC trước khi bỏ giờ, giá trị ngày Excel thực có định dạng dd/mm/yyyy. Dữ liệu văn bản bao gồm số điện thoại có số 0 ở đầu, dấu +, chuỗi giống công thức và Unicode; không ghi công thức, CV, liên kết, mật khẩu hay cover letter. Sử dụng cột có chiều rộng cố định để không phụ thuộc phông chữ khi tạo XLSX trên Linux. Nếu vượt giới hạn ô Excel hoặc kích thước 64 MiB, trả lỗi / trạng thái Failed, không cắt dữ liệu.

## Nâng cấp database

Chạy database/03_application_exports.sql một lần trên JobPortalDb_3Layers đã có schema 8.2 (chạy lại an toàn). Không chạy lại 02_seed.sql.
Docker Compose: sql-init chạy migration sau 01_schema.sql và chỉ seed khi bảng Users rỗng; cấp quyền SELECT/INSERT/UPDATE schema dbo cho tài khoản ứng dụng hiện có. Khi nâng cấp bản Compose đang chạy, chạy lại sql-init rồi dựng lại API; không xóa volume SQL.
Không cần volume xuất riêng vì tệp xuất nền lưu riêng tư trong bảng SQL có volume bền vững.

## Tính bền vững, phân quyền và audit

Ngưỡng được quyết định từ cùng một tập TOP(5001) đơn đã đọc (trước khi tổng hợp kỹ năng); không đếm rồi truy vấn lần nữa cho nhánh đồng bộ. Tác vụ nền đọc lại toàn bộ đơn tin ở thời điểm xử lý, không phải ảnh chụp cố định thời điểm gửi yêu cầu. Queue không phụ thuộc vòng đời HTTP; worker lấy yêu cầu nguyên tử bằng trạng thái Processing, ClaimToken và lease hai phút; tiến trình dừng trước commit thì lease hết hạn và worker tiếp theo lấy lại, tối đa ba lần thử. Claim cũ không thể ghi đè kết quả claim mới. Trạng thái Ready, nội dung XLSX VARBINARY(MAX), một thông báo trong Notifications và audit Ready nằm trong **cùng một giao dịch SQL**: không có tệp tạm công khai, không tệp mồ côi, không thông báo Ready nếu giao dịch rollback. Khởi động lại/thay container API không làm mất trạng thái hoặc tệp vì SQL volume vẫn giữ nguyên. File hết hạn sau 7 ngày: không tải được, worker dọn bytes và giữ metadata trạng thái Expired. Không gửi email chứa dữ liệu hoặc tự tải tệp.

Kiểm tra quyền lúc đọc tập dữ liệu, lúc ghi yêu cầu/ghi audit đồng bộ, lúc worker đọc và commit, lúc xem/tải. Nếu mất quyền thì không xuất bản tệp/thông báo Ready. Thao tác audit gồm ExportApplications (đồng bộ), QueueApplicationExport (202), ApplicationExportReady và DownloadApplicationExport (download đủ quyền); chỉ chứa actor, JobId, ExportId nếu có, rowCount nếu có và thời gian SQL UTC; không chứa trường PII/bytes. Audit ghi nhận máy chủ xử lý/xuất bản response, không xác nhận người dùng đã lưu tệp.

Cấu hình ApplicationExports:WorkerEnabled mặc định true; chỉ đặt false khi kiểm thử điều khiển queue có chủ đích. Worker tự retry có giới hạn. Không gọi POST export lại nếu phản hồi mạng không rõ; kiểm tra danh sách yêu cầu trước khi gửi yêu cầu mới.

