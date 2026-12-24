# Mục 8.2 — tải CV theo quyền và audit

Đối chiếu NV-UT-04, Bảng 3.22: xác thực, kiểm tra quyền trên chính tài nguyên, trả CV dạng stream và ghi nhật ký. Kể cả khi CV gốc đã xóa mềm hoặc ứng viên đặt CV khác làm mặc định, nhà tuyển dụng vẫn chỉ xem CV đã được nộp cùng đơn.

| API | Quyền |
|---|---|
| GET /api/candidate/resumes/{id} | Chủ sở hữu CV đang hoạt động |
| GET /api/recruiter/applications/{id}/resume | Nhà tuyển dụng thuộc công ty của tin; id là mã đơn, không phải mã CV |
| GET /api/admin/resumes/{id}/download | Admin được xác thực |

Nhà tuyển dụng không có API tải trực tiếp CV bất kỳ bằng ResumeId. Đường dẫn private dùng chính khóa lưu trữ trong DB, kiểm tra MIME/đuôi/tồn tại/độ dài, không trả tên vật lý. Sai vai trò 403, không đăng nhập 401, thiếu tài nguyên hoặc ngoài phạm vi 404. Trả attachment, no-store, nosniff. Thành công hoặc file vật lý thiếu phải commit audit trước khi trả, chứa user ID, Resume ID, action (DownloadResume hoặc ResumeFileUnavailable), SQL UTC timestamp; không ghi nội dung, đường dẫn hoặc tên tệp. Nếu audit thất bại không trả stream.

## Kiểm thử
- ResumeAccessHttpTests: kiểm tra role, đúng ID theo route, 401/403/404, tham số query không thay CV theo đơn, attachment và header bảo mật. Fake repository; không chứng minh SQL.
- ResumeAccessSqlTests: chỉ chạy với database thử riêng JobPortalDb_DotTest_* trên localhost\SQLEXPRESS, kiểm tra instance và DB trước ghi. Tạo dữ liệu giả, hai CV khác nhau, đơn liên kết CV ban đầu, đổi mặc định và xóa mềm; tải đúng bytes hai lần, Admin, từ chối công ty khác, audit từng lần và khi thiếu file. Không chạy database thật.
- Khi kiểm thử qua Swagger trên môi trường biệt lập, đăng nhập Candidate và tải CV; đăng nhập Recruiter công ty sở hữu đơn dùng GET theo applicationId, so byte/hash; đăng nhập công ty khác nhận 404; dùng Admin tải đúng resumeId. Chỉ đánh dấu Master Plan sau khi SQL và API thực tế xác minh.



## Kết quả xác minh 24/12/2026
- Build trên Windows, 71 xUnit đạt, 8 SQL Express test bỏ qua khi chưa cấu hình test DB Windows; 1 Redis test thật trong 71 test. Không phải kết quả fake repository thay thế kiểm thử SQL.
- API native + SQL Server/Redis Docker biệt lập, xác minh tên DB/host/login trước khi tạo dữ liệu giả: nhà tuyển dụng tải hai lần đúng SHA-256 của DOCX ban đầu kể cả ứng viên xóa mềm và chọn mặc định PDF khác. Query resumeId không đổi tài nguyên; hai lần tải đúng hai audit, Admin tải đúng DOCX với audit, ứng viên tải PDF của mình với audit, sai role 403, chưa đăng nhập 401, công ty khác và CV bên ngoài 404. Không lộ đường dẫn, attachment, MIME, no-store, nosniff.
- Tạo mới một CV PDF giả + đơn, tải thành công; tạm di chuyển duy nhất file của fixture mới sang thư mục thử nghiệm, tải 404 với ResumeFileUnavailable và không có DownloadResume mới; trả file về nguyên vị trí và tải lại đúng SHA-256. Không chạm dữ liệu thật hoặc CV thật.
- UI nhà tuyển dụng liên kết download sẽ thực hiện 8.4; bộ Compose API container chưa chạy lại. 