# Lưu CV an toàn (mục 4.3)

Chỉ dùng PDF giả trong môi trường demo, không tải CV thật.

1. Mở Swagger. Đăng ký hoặc đăng nhập bằng tài khoản Candidate, rồi dùng Authorize.
2. Chọn POST /api/candidate/resumes, chọn PDF tối đa 5 MiB. Thành công trả 201 và resumeId. Sau đó dùng GET /api/candidate/resumes/{id} với cùng tài khoản để tải lại.
3. Tài khoản khác nhận 404, kể cả khi biết mã CV. CV seed không có file vật lý cũng trả 404. Quyền tải theo hồ sơ ứng tuyển dành cho Nhà tuyển dụng thuộc 8.2, chưa mở trong bản này.

Tệp được đổi tên bằng GUID, lưu ngoài thư mục ứng dụng và webroot. SQL chỉ lưu thông tin tệp, đối chiếu chủ hồ sơ và giới hạn tối đa 5 bản. API kiểm tra dung lượng, chữ ký đầu PDF và đoạn kết; đây không phải công cụ quét mã độc. Khi tải lại, file là attachment và không cache. Không cho thư mục này phục vụ tệp trực tiếp, không thêm vào Git hoặc ZIP bàn giao.

Mặc định Windows lưu dưới LocalAppData của tài khoản chạy API. Cấu hình ResumeStorage__Path để trỏ đến nơi riêng. Docker lưu trong volume riêng demo-cv, không đi kèm bản ZIP. Không dùng docker compose down -v nếu muốn giữ file và dữ liệu demo.

