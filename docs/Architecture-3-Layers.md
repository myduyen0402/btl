# Kiến trúc ba lớp (API – BLL – DAL)

## Sơ đồ phụ thuộc
```mermaid
flowchart TD
    UI[AngularJS / Swagger / Postman] --> API[API - Presentation]
    API --> BLL[BLL - Business Logic]
    BLL --> DAL[DAL - Data Access]
    DAL --> SQL[(SQL Server)]
    DAL --> Cache[(Redis)]
    DAL --> CV[(Kho CV riêng)]
    DAL --> SMTP[MailHog]
    API -. DTO .-> Model[Model - Dữ liệu và hợp đồng]
    BLL -. DTO .-> Model
    DAL -. DTO .-> Model
```

Ba lớp là **ba trách nhiệm chức năng**, không phải số lượng tệp .csproj: Model là thư viện kiểu dữ liệu dùng chung, không nhận request, không tự gọi database, không điều phối use case. Project test độc lập.

| Lớp | Trách nhiệm | Tệp minh họa |
|---|---|---|
| API | Route HTTP, role/policy, model binding, trả mã HTTP và file; giao diện | `API/Controllers/ResumesController.cs`, `API/Configuration/JwtConfiguration.cs` |
| BLL | Kiểm tra quy tắc nghiệp vụ, xử lý luồng use case, băm mật khẩu, refresh/reset, gửi thông báo sau commit, chọn xuất Excel tức thời hoặc xếp hàng | `BLL/Services/ResumeService.cs`, `BLL/Services/RecruitingWorkflowService.cs`, `BLL/Exports/ApplicationExportService.cs`, `BLL/Security/AccountRegistrationService.cs` |
| DAL | Query có tham số Dapper, repository, access scope, SQL transaction bảo vệ ghi đồng thời, lưu file riêng, cache và adapter SMTP | `DAL/Repositories/DapperApplicationIntake.cs`, `DAL/Repositories/DapperApplicationExports.cs`, `DAL/Storage/PrivatePdfStore.cs`, `DAL/Cache/CatalogueCache.cs` |
| Model | DTO, dữ liệu/enum, giá trị dẫn xuất và invariant thuần để BLL và DAL dùng chung | `Model/Contracts/`, `Model/Rules/IntakeTransitions.cs` |

## Đối chiếu với cấu trúc trước đây
- JobPortal.Api → API: giữ HTTP, chuyển xử lý nghiệp vụ vào BLL và adapter lưu trữ vào DAL.
- JobPortal.Application → BLL services, Model (DTO), DAL interfaces.
- JobPortal.Infrastructure → DAL repositories.
- JobPortal.Domain → Model contracts/rules.

## Ví dụ: nộp CV
1. API nhận multipart, kiểm tra quyền Candidate, kích thước request; truyền stream + metadata vào `ResumeService`.
2. BLL kiểm tra loại tệp, tên, giới hạn 5 MiB, điều phối lưu an toàn và lưu bản ghi; khi bị từ chối dứt khoát thì dọn file, khi kết quả commit không rõ thì không xóa file có thể đã được lưu.
3. DAL kiểm tra nội dung PDF/DOCX, lưu file ngoài web root, dùng Dapper và SQL transaction để giữ tối đa 5 CV và quyền theo hồ sơ. Trả kết quả qua Model.
4. BLL tạo `ResumeInfo`; API trả HTTP 201 / 409 / 415 và đường dẫn tải đúng quyền.

## Ví dụ: xuất danh sách ứng viên
API xác thực vai trò NTD/Admin → BLL lấy tối đa 5.001 hồ sơ thuộc đúng phạm vi và quyết định xuất XLSX trực tiếp (≤5.000) hoặc trả 202/xếp hàng → DAL kiểm tra phạm vi, lưu trạng thái/bytes/audit trong transaction → BLL Worker xử lý queue với claim token, quyền được kiểm tra lại; API chỉ cho tải kết quả sẵn sàng.

## Giữ dữ liệu và chức năng của bài đang làm
Nguồn là mã Job Portal của nhóm Vũ, không chép mã Hiếu. Giữ .NET 8, Dapper và câu SQL dùng tham số, route, JSON, kiểm tra quyền, giao diện, SQL schema và transaction đã có; tách phần điều phối khỏi Controller. Một số kiểm tra quy tắc cần thực hiện ngay trong giao dịch SQL để không tạo race condition; các invariant thuần được chia sẻ qua Model. Đây là bản riêng, dữ liệu demo, volume và CV storage đều tách khỏi bản cũ. Không cam kết rằng tất cả yêu cầu tương lai (interview/offer, báo cáo, CI/CD) đã hoàn thành chỉ vì đã đổi bố cục.

Báo cáo Word bản cũ vẫn nằm trong thư mục gốc của dự án trước chuyển đổi. Cập nhật mô tả báo cáo trước khi nộp; Draw.io trong `docs/diagrams/JobPortal_Diagrams_v2.drawio` đã thay đúng trang Hình 3-4, giữ nguyên năm trang khác.
