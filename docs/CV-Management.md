# Candidate CV management — NV-UV-02 (7.2; extends 4.3)

All actions require a Candidate JWT. List and download return only the caller's active CVs; an unknown ID, another owner's ID or soft-deleted ID returns 404.

- GET /api/candidate/resumes → array of resumeId, displayName, originalName, sizeBytes, contentType, isDefault, uploadedAt (UTC), hasFile. No storage key or physical path. hasFile reflects actual regular file, valid stored format and expected byte length; seed metadata with missing bytes stays false.
- POST /api/candidate/resumes → multipart file and optional displayName (text, 1–100 chars). 201 same metadata. PDF or DOCX, ≤5 MiB and ≤5 active CVs per applicant. Unsupported/disguised format 415, oversized 413, profile missing or CV count limit 409. Upload policy permits 12 attempts/minute per validated account.
- GET /api/candidate/resumes/{id} → attachment with validated server-side MIME, no-store/nosniff; missing file 404.
- PUT /api/candidate/resumes/{id} with {"displayName":"CV mới"} → 200 metadata.
- POST /api/candidate/resumes/{id}/default → 200 metadata; missing bytes 409.
- DELETE /api/candidate/resumes/{id} → 204. Soft delete only. Physical bytes and SQL row are preserved, so an existing application reference remains. Recruiter download is a separate company-scoped API, not this owner route.

First active CV becomes default. Subsequent mutations normalize to one active default (preserving existing default), and deletion of the default picks newest remaining active CV. The applicant row is locked transactionally to serialize count/default changes. Audit entries record only actor, action, object ID, time; no CV names, contents, or storage keys in audit. If commit outcome is ambiguous, preserve the randomly named private file rather than deleting potentially committed data; rejected uploads are removed. A separately authorized orphan reconciliation job is not included.

PDF retains the previous signature/version and EOF checks. DOCX requires ZIP signature, validated OOXML content types, office document relationship and Word document root/body. All ZIP parts are read under entry/count/expanded limits (512 entries, 12 MiB per part, 32 MiB total), safe names and internal relationship resolution; no traversal, macros, OLE/embedded packages, ActiveX, DTD, external object/template links. Ordinary HTTP/HTTPS/mailto hyperlinks are not fetched. This is a bounded format check, not malware scanning. Files use a GUID name outside the app/static-file tree, reject reparse-point directories/files and never expose storage paths. Client Content-Type is ignored.

No actual CV data created from seed metadata. Application submission must verify active owned CV and current file presence using PrivatePdfStore.Exists(key,size,mime). The retained file can later be read only via authorized recruiter route bound to its existing application.

Run ordinary dotnet test without JOBPORTAL_TEST_SQL for fixture file validator and fake HTTP/owner/rate-limit tests. The CV SQL management test runs only on an explicitly isolated JobPortalDb_DotTest_* database and uses fictional data and a new temporary directory. Do not claim real SQL verification until its guarded test completed.

## Kiểm thử tích hợp thực tế ngày 24/12/2026

SQL/Redis/MailHog trong Docker test riêng, API native: PDF và mẫu Word DOCX thật cùng được chấp nhận, tệp sai chữ ký/ZIP không phải Word trả 415, quá 5 MiB trả 413. Hai định dạng tải xuống đúng byte gốc với Content-Disposition attachment; không lộ storage key hoặc URL tĩnh. Sai chủ 404; đặt tên và mặc định, tối đa 5 CV, xóa mềm rồi thêm lại, hồ sơ thiếu file có hasFile=false, download 404 và đặt mặc định 409. CV đã gắn với đơn được xóa mềm nhưng vẫn giữ link và bytes; tải dưới owner route trả 404 sau xóa. Rate limit theo tài khoản trả 429, tài khoản khác vẫn sử dụng được. Edge mobile 390px đăng ký, chuyển từ ứng tuyển chưa có CV tới màn tải, upload/đổi tên/download DOCX, quay lại nộp đơn. Mẫu CV Word công khai là tài liệu trống, kiểm tra một trang bằng Microsoft Word/PDF; không phải CV do người dùng tải lên. 48 xUnit đạt, 7 SQL Windows chuyên biệt bỏ qua; kiểm thử HTTP/Edge trên Docker test là riêng, chưa rebuild API container đầy đủ.
