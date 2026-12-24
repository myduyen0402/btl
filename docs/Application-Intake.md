# Mục 8.1 — Quy trình trạng thái đơn ứng tuyển

Đối chiếu NV-UT-02, NV-UT-03, Bảng 3.36 và sơ đồ Hình 3-6. Dùng bảng Applications (RowVer) và ApplicationStatusHistory có sẵn, không thay đổi schema hoặc chạy lại seed.

## Hợp đồng API
| Phương thức | Đường dẫn | Quyền |
|---|---|---|
| GET | /api/candidate/applications/{id} | Ứng viên sở hữu đơn |
| GET | /api/recruiter/applications/{id} | Nhà tuyển dụng thuộc công ty đăng tin |
| PUT | /api/recruiter/applications/{id}/status | Nhà tuyển dụng thuộc công ty đăng tin |
| POST | /api/candidate/applications/{id}/withdraw | Ứng viên sở hữu đơn |

GET trả trạng thái, lịch sử theo ChangedAt rồi HistoryId, và rowVersion (base64 của SQL rowversion 8 byte). Không trả đường dẫn file, thư giới thiệu hoặc ghi chú phỏng vấn nội bộ. API không cache dữ liệu riêng.

Ví dụ PUT (chỉ dùng mã và phiên bản của đơn **thử nghiệm** hiện có):
```json
{"status":"Screening","rowVersion":"<giá trị lấy từ GET>","reason":null}
```
Khi loại hồ sơ: status = Rejected và reason bắt buộc, tối đa 255 ký tự. Rút đơn POST gửi rowVersion và reason tùy chọn.

- Applied → Screening: tiếp nhận hồ sơ.
- Applied / Screening / Interview / Offer → Rejected (nhà tuyển dụng) hoặc Withdrawn (ứng viên).
- Hired, Rejected, Withdrawn là trạng thái cuối; không cho nộp lại cùng tin.
- Booking thực tế mới tạo Screening → Interview; Interview → Offer đòi kết quả Passed và gửi offer; Offer → Hired khi ứng viên đồng ý. Quy tắc chung ở Domain.IntakeTransitions; endpoint generic không cho giả lập các sự kiện 9.x.
- Khi rút/loại đơn, hủy lịch Scheduled/Confirmed/RescheduleRequested. Nếu đang Offer, ứng viên rút thì Offer chuyển Declined; nhà tuyển dụng loại thì thu hồi (Withdrawn). Yêu cầu offer đang Sent.
- 401 chưa đăng nhập; 403 sai vai trò; 404 không có quyền trên đơn/mã không tồn tại; 400 input thiếu/sai, 409 sai thứ tự hoặc rowVersion cũ, cần GET lại.
- Ứng viên vào Đơn của tôi → Xem lịch sử → Rút đơn (lý do tùy chọn). Mọi thay đổi trạng thái, lịch sử, audit metadata và thông báo in-app được commit trong cùng giao dịch; không log lý do vào AuditLogs.

## Bằng chứng 24/12/2026
- xUnit: 70 đạt, 7 SQL Express test bỏ qua do không cấu hình test DB Windows; gồm 1 kiểm thử Redis thật. Build 0 lỗi/cảnh báo.
- Kiểm thử HTTP trực tiếp trên SQL Server/Redis Docker riêng: hai nhà tuyển dụng cùng công ty, cùng RowVer, Screen/Reject cạnh tranh → đúng một 200, một 409; đúng một lịch sử mới, một thông báo ứng viên, một audit; không phát sinh lịch hoặc offer giả. Ngoài công ty và ứng viên khác 404, role sai 403, thiếu lý do loại 400, Applied → Offer/Interview 409, version sai 400.
- Ứng viên rút đơn → lịch sử, thông báo nhà tuyển dụng, rút lại 409, nộp trùng 409. Dùng hồ sơ giả có lịch Confirmed hoặc Offer Sent để kiểm tra hủy lịch và Declined; đây không phải tính năng tạo lịch/gửi offer 9.x đã hoàn thành.
- Kiểm thử Edge mobile 390px: xem lịch sử, nhập lý do, rút đơn, trạng thái cuối không còn nút rút, đăng xuất, không tràn ngang hoặc lỗi JS.
- Tất cả cập nhật dữ liệu chỉ chạy trong SQL Docker biệt lập, không dùng database chính. Chưa hoàn thiện UI nhà tuyển dụng (8.4), tải CV (8.2), Excel (8.3), lịch/offer (9.x). Chưa chạy lại Compose API container đầy đủ.

## Tự thử trên Swagger
1. Chạy API ở Development. Tạo ứng viên/nhà tuyển dụng thử nghiệm (không sử dụng dữ liệu đang dùng), công ty/tin được duyệt, nộp CV và đơn thử.
2. Đăng nhập nhà tuyển dụng, Authorize bằng JWT; GET đơn để sao chép rowVersion; PUT Screening. GET lần nữa xem phiên bản và lịch sử mới.
3. PUT lại bằng version ban đầu: 409. PUT Rejected bỏ lý do: 400. Đăng nhập nhà tuyển dụng công ty khác, GET cùng id: 404.
4. Đăng nhập ứng viên sở hữu, xem lịch sử rồi rút đơn nếu còn xử lý. Không dùng ID dữ liệu thật để thử ghi.
5. Collection Postman `JobPortal-Application-Intake.postman_collection.json` sử dụng token/ID/phiên bản do bạn đặt; không lưu token thật trong repository.
