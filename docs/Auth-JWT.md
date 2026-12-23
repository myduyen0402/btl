# Xác thực Job Portal – bản thử trên Windows

- Swagger: http://localhost:5186/swagger/index.html
- MailHog: http://127.0.0.1:58025
- Bản này dùng SQL Server thử riêng; không dùng thông tin cá nhân thật.

Đăng ký trong `POST /api/auth/register`. Ứng viên: gửi fullName, email, password, role là Candidate hoặc không gửi role. Nhà tuyển dụng: role là Recruiter, thêm companyName và taxCode (10 chữ số, hoặc 10 chữ số + dấu gạch + 3 chữ số). Công ty vừa tạo ở trạng thái Pending; tài khoản có thể đăng nhập nhưng chưa được quản lý tin. Không tự đăng ký Admin và không tự gia nhập công ty theo mã số thuế trùng.

Mật khẩu mới: tối thiểu 12 ký tự, có chữ và số, tối đa 72 byte UTF-8. BCrypt cho mật khẩu mới; tài khoản demo cũ tạo bằng Identity vẫn đăng nhập được. Hash dùng chung trong tập dữ liệu seed không dùng để đăng nhập hoặc kích hoạt tài khoản đặc quyền. Quy định 12 ký tự là bản triển khai chặt hơn so với mốc 8 ký tự trong bản báo cáo cũ.

Đăng nhập với `POST /api/auth/login`. Dán trường `token` vào Authorize để gọi `GET /api/auth/me`. Access token 15 phút. `POST /api/auth/refresh` nhận refreshToken, trả cặp token mới và thay refresh token cũ; đây là phiên 7 ngày kể từ lúc đăng nhập. `POST /api/auth/logout` thu hồi refresh; xóa cả hai token trên máy khách. Access token đã cấp có thể còn sống tối đa 15 phút khi đăng xuất. Khi đổi mật khẩu thì access và refresh cũ đều bị từ chối.

Với `POST /api/auth/forgot-password`, nhập email demo, rồi mở liên kết MailHog để đặt mật khẩu mới. Liên kết chỉ dùng một lần, hạn 30 phút. Hộp thư MailHog chỉ dành cho local Development; không bật ở môi trường công khai. Không đưa mật khẩu, JWT, hoặc hộp thư demo vào GitHub hay video.

`tests/Verify-AuthMail.ps1` chạy ca thư chào mừng và reset bằng tài khoản giả trên DB thử `JobPortalDb_DotTest_*`. Nhóm 3.1–3.4 là xác thực API; giao diện thật, cập nhật hồ sơ công ty và triển khai sản xuất không nằm trong lần này.


