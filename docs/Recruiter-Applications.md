# Quản lý ứng viên theo tin tuyển dụng (8.4)

## Giao diện

1. Đăng nhập với tài khoản nhà tuyển dụng, mở **Tin của tôi**.
2. Tại mỗi tin, bấm **Ứng viên** (hoặc **Quản lý ứng viên** trong chi tiết tin).
3. Tìm theo họ tên, lọc trạng thái và kỹ năng; chọn số đơn trên một trang, bấm **Lọc hồ sơ**.
4. Mở **Chi tiết** xem hồ sơ, kỹ năng, thư giới thiệu và lịch sử trạng thái.
5. Bấm **Tải CV gốc** để tải CV gắn với đơn đã nộp. Đây là API có xác thực, không phải đường dẫn trực tiếp đến ổ đĩa/đường dẫn công khai. CV mặc định thay đổi sau khi nộp không ảnh hưởng đến CV gắn với đơn.
6. Chuyển từ Đã nộp sang Sàng lọc hoặc loại hồ sơ với lý do bắt buộc. Các bước phỏng vấn và offer dùng nghiệp vụ riêng.
7. Nếu API báo 409, giao diện tải lại chi tiết và danh sách theo bộ lọc đã áp dụng, không tự gửi lại yêu cầu thay đổi. Nếu trang cuối hết đơn phù hợp sau cập nhật, giao diện về trang cuối hợp lệ.
8. **Xuất Excel** xuất toàn bộ đơn của tin đã chọn, không phải chỉ trang/bộ lọc hiện tại. Trên 5.000 đơn, yêu cầu được xử lý nền; xem trạng thái trong **Làm mới lịch sử xuất** và chỉ tải khi sẵn sàng.

Admin có thể xuất Excel từng tin ở **Duyệt tuyển dụng**; không có quyền dùng API đọc hồ sơ chi tiết dành riêng cho Recruiter.

## API đọc mới

| Phương thức / đường dẫn | Mô tả |
| --- | --- |
| `GET /api/recruiter/jobs/{jobId}/applications?page=1&pageSize=12&status=Applied&skillId=1&name=Nguyễn` | Danh sách một tin, lọc tên theo chuỗi Unicode nguyên văn, trạng thái và mã kỹ năng; sắp xếp `AppliedAt DESC, ApplicationId DESC`. |
| `GET /api/recruiter/jobs/{jobId}/applications/{applicationId}` | Chi tiết đúng đơn và đúng tin: hồ sơ ứng viên, kỹ năng, liên hệ, thư giới thiệu, tên/loại CV đính kèm, trạng thái, rowVersion và lịch sử. |
| `PUT /api/recruiter/applications/{id}/status` | API 8.1 có sẵn: `{"status":"Screening","rowVersion":"<base64 8 byte>","reason":null}`; từ chối bằng trạng thái `Rejected` và lý do bắt buộc. |
| `GET /api/recruiter/applications/{id}/resume` | API tải CV 8.2 có sẵn; chỉ tải tài liệu gắn với đơn. |

Các API đọc chỉ dùng Bearer token, không nhận CompanyId của khách hàng. SQL xác minh Recruiter đang hoạt động, không bị xóa, có CompanyId hiện tại khớp công ty của tin. Đồng nghiệp cùng công ty được xem, dù không phải người tạo tin. Khác công ty hoặc sai JobId/đơn trả 404; khách chưa xác thực 401; vai trò khác 403. Bộ lọc không hợp lệ trả 400. Tin hợp lệ không có đơn trả 200 với totalItems=0.

Ngày nộp và lịch sử lưu UTC, API trả ISO 8601 có múi giờ UTC, giao diện và Excel hiển thị giờ/ngày Việt Nam (UTC+07). Ngày sinh là ngày lịch, không chuyển múi giờ.

Thư giới thiệu chỉ có trong chi tiết đúng phạm vi, hiển thị văn bản thường, không chèn HTML. Danh sách và Excel không chứa thư giới thiệu, CV path, URL tải CV hoặc nội dung CV. Tải tệp dùng Bearer và Content-Disposition, không đưa token vào URL.

## Ca kiểm thử hồi quy

- Hai ứng viên có cùng ngày nộp, bộ lọc trùng tên/kỹ năng, phân trang 1: thứ tự cố định theo ApplicationId.
- Điều chỉnh trạng thái ở trang cuối khiến đơn không còn khớp bộ lọc; danh sách về trang cuối hợp lệ.
- Hai nhà tuyển dụng cùng công ty: A cập nhật trước, B dùng rowVersion cũ nhận 409; không có lần ghi thứ hai trong lịch sử hoặc thông báo.
- Chọn đơn A rồi B khi A tải lâu: A không thay thế chi tiết B. Rời trang hoặc đăng xuất cũng vô hiệu phản hồi và tệp tải muộn.
- Lọc tên có dấu; ký tự `%`, `_`, `[`, `~` được xử lý như văn bản.
- CV được gắn khi nộp là DOCX, sau đó ứng viên thay CV mặc định thành PDF: tải vẫn là đúng DOCX gốc; nhà tuyển dụng khác công ty không được tải.
- Xuất 5.000 hồ sơ trực tiếp, 5.001 hồ sơ nhận 202; 202 không phát sinh tệp tải. Lịch sử cho phép tải kết quả Ready trong thời hạn lưu giữ.
