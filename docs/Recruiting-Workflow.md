# API Công ty và Tin tuyển dụng (Master Plan 5.1–5.3)
- Nhà tuyển dụng: GET/PUT /api/recruiter/company (tự xác định công ty từ tài khoản); POST /api/recruiter/company/resubmit.
- Admin: /api/admin/companies?status=Pending, GET /api/admin/companies/{id}/profile; POST /api/admin/companies/{id}/approve, /reject, /lock. Từ chối và khóa cần JSON {"reason":"..."}.
- GET /api/recruiting/catalogue trả ngành nghề và kỹ năng đang dùng. /api/recruiter/jobs hỗ trợ GET/POST; /api/recruiter/jobs/{id} hỗ trợ GET/PUT/DELETE. Skills có dạng [{"skillId":1,"isRequired":true}]. Tin đã có đơn trả 409 nếu xóa. Giá trị lương là đồng/tháng, hạn nộp là ngày Việt Nam.
- POST /api/recruiter/jobs/{id}/submit hoặc /close. Admin: GET /api/admin/jobs?status=Pending, GET /api/admin/jobs/{id}, POST /api/admin/jobs/{id}/approve hoặc /reject. Xử lý lại cùng tin đang không còn Pending trả 409.
- Sau khi duyệt, dùng GET /api/jobs?keyword=... để kiểm tra công khai qua đúng API tìm việc đã có. Sửa tên hoặc mã số thuế công ty đã duyệt đưa công ty về Pending; khác với khóa công ty, thao tác này không tự chuyển tin sang Closed.
- Các thay đổi trạng thái và thông báo trong ứng dụng được ghi cùng giao dịch. Email minh họa chỉ sử dụng cấu hình MailHog cục bộ hiện có, sau khi ghi thành công. Không bao gồm tác vụ hết hạn, gửi lại SMTP nền, Redis, nhập Excel, hay giao diện web. Phần logo chỉ giữ giá trị hiện có; chưa có tải logo lên.
- Chỉ chạy kiểm thử tích hợp với JOBPORTAL_TEST_SQL trỏ vào cơ sở dữ liệu riêng JobPortalDb_DotTest_*. Không chạy seed hay test ghi lên JobPortalDb.
