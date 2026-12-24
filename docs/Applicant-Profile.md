# NV-UV-01 – Hồ sơ cá nhân và kỹ năng (7.1)

## API và giao diện
- Candidate GET/PUT `/api/candidate/profile`, xác định chủ hồ sơ từ JWT, không nhận UserId/ApplicantId để sửa. Candidate đăng nhập → Hồ sơ của tôi → nhập thông tin → lưu → tải lại. Tên nằm trong Users; Applicants và ApplicantSkills hiện có được cập nhật trong một giao dịch SQL.
- Recruiter GET `/api/recruiter/applicants/{id}` chỉ đọc khi ứng viên có đơn thuộc tin của công ty mình; người ngoài trả 404; Candidate/Admin không được gọi route này (403). UI quản lý đơn của Recruiter sẽ kết nối API này ở tuần 4. Chưa có chức năng nộp đơn (7.3).
- Họ tên bắt buộc, phone tùy chọn 9–15 chữ số, dấu + đầu tùy chọn, ngày sinh không trong tương lai, lương không âm. Có vị trí/địa điểm mong muốn, giới thiệu, học vấn, kinh nghiệm. Tối đa 50 kỹ năng, Basic/Good/Expert, số năm tùy chọn 0–99,9, một chữ số sau dấu thập phân; không trùng hoặc thêm kỹ năng ngưng dùng. Kỹ năng ngưng dùng đã liên kết có thể giữ hoặc bỏ, không được chọn mới. SQL kiểm tra lại danh mục thay vì tin cache.
- Audit chỉ actor/action/object ID, không ghi OldValue/NewValue chứa dữ liệu cá nhân; API trả Cache-Control: no-store. Không ghi dữ liệu hồ sơ vào request logs. Không mở quyền DELETE bảng Applicants; chỉ ApplicantSkills. Gợi ý/cached recommendation sẽ thực hiện ở 10.1, cần invalidate nếu thay đổi skill/location/salary.

## Kết quả xác minh
24/12/2026: 39 xUnit pass, 5 SQL Windows suite skip (44 total, một Redis test chạy thật); riêng thực hiện HTTP trên Docker SQL/Redis test (API native) với hai Candidate, hai Recruiter khác công ty và application hư cấu đã tồn tại từ fixture trước, không giả định đã triển khai 7.3.
- Profile GET/PUT, quyền 401/403/404, truy vấn gắn id ngoài không xem được hồ sơ khác; recruiter cùng công ty có đơn đọc đúng hồ sơ, recruiter ngoài công ty bị 404.
- Lưu/tải lại toàn bộ trường, kỹ năng và 2,5 năm; tên/salary/date đúng; từ chối phone sai, ngày tương lai, trùng, số năm sai và skill không tồn tại không ghi dở. Ngưng dùng giữ link cũ, từ chối thêm link mới, bỏ link không xóa danh mục. Audit metadata-only đúng số lượt save; 9 marker dữ liệu hồ sơ thử không xuất hiện trong request log. Response không lưu cache.
- Edge headless 390px: Candidate đăng nhập, mở hồ sơ, sửa tên/địa điểm/lương, thêm và cập nhật mức độ/số năm, lưu & tải lại, ngưng dùng skill cũ rồi sửa giới thiệu vẫn giữ liên kết, logout ẩn hồ sơ; không tràn ngang/lỗi JS.
- SQL app user Docker riêng xác nhận DELETE ApplicantSkills=1, DELETE Applicants=0. Không thay đổi database người dùng; full API container chưa rebuild.
