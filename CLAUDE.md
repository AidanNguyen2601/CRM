# CRM – quy tắc khi sửa code

ASP.NET Core 10 MVC + EF Core (SQL Server), giao diện Razor + Bootstrap 5, tiếng Việt là ngôn ngữ chính (có bản dịch tiếng Anh).
Ứng dụng di động Flutter ở `mobile/` gọi `/api/mobile/v1`. Lịch sử và quyết định thiết kế: `docs/HISTORY.md`.

## Cấu trúc
- `src/CRM.Web/Controllers` – mỗi chức năng một controller, kế thừa `CrmControllerBase` (`Db`, `CurrentUserId`, `NotAllowed()`, `CanAccessAsync`).
  `Controllers/Api` – REST `/api/v1` (khoá API) và `/api/mobile/v1` (token app).
- `src/CRM.Web/Infrastructure` – nghiệp vụ (`*Service`), đăng ký trong `Program.cs` (`AddScoped`).
- `src/CRM.Web/Models/Entities` – thực thể theo nhóm file; `Data/CrmDbContext.cs` cấu hình; `Data/SchemaUpgrader.cs` nâng cấp DB.
- `tests/CRM.Web.Tests` – xUnit; `tools/schema-check.sh` – so khớp schema.

## Thay đổi cấu trúc DB (bắt buộc)
DB tạo bằng `EnsureCreated`, DB đã có được nâng cấp bằng `SchemaUpgrader` (không dùng EF Migrations).
- Thêm bảng / cột / index: sửa thực thể + `CrmDbContext` **và** thêm một `yield return """..."""` **mới ở cuối** `SchemaUpgrader` (không sửa bước đã chạy trên site thật).
- SQL phải idempotent (`IF OBJECT_ID(...) IS NULL`, `IF COL_LENGTH(...) IS NULL`) và đặt tên đúng như EF sinh: `PK_Bảng`, `IX_Bảng_Cột`, `FK_Bảng_BảngĐích_Cột`; EF tự tạo index cho mỗi khoá ngoại.
- Mọi khoá ngoại là `ON DELETE NO ACTION` (quy ước `DeleteBehavior.Restrict`). Trường chỉ để tham chiếu mà không muốn chặn việc xoá (phiếu thu, hoá đơn từ bảng phụ…) thì để `int?` không có navigation / FK.
- Cột bắt buộc thêm vào bảng cũ cần `CONSTRAINT [DF_Bảng_Cột] DEFAULT ...`.
- Kiểm tra trước khi commit: `tools/schema-check.sh D:/Backups/CRM/CRM_DB_auto_<mới nhất>.bak` phải báo **KHỚP**.

## Bản dịch, phân quyền, menu, hướng dẫn
- Mọi chuỗi hiển thị dùng `T("...")` (view) / `I18n.T("...")` (code); thêm bản dịch vào `Infrastructure/I18n.cs` (file dùng CRLF), không để trùng khoá. `[Display(Name = "...")]` trong thực thể cũng cần bản dịch.
- Controller mới: thêm vào danh sách module trong `Infrastructure/Permissions.cs` (tên action `Delete*`/`Remove*` → quyền Xoá, `Create` → Thêm, `Save` có Id → Sửa, POST khác → Sửa, GET → Xem), mục menu trong `Views/Shared/_Layout.cshtml`, icon trong `Infrastructure/Icons.cs`.
- Quyền xem dữ liệu: `Db.Customers.VisibleTo(User, Db)` (nhân viên KD thấy khách mình phụ trách), `User.SeesAll()` (quản trị / quản lý), `User.IsSupportDesk()` (thêm CSKH); thao tác chỉ quản lý: `[Authorize(Roles = AppRoles.ManagerGroup)]`.
- Hướng dẫn trong ứng dụng `Guide/GuideContent.cs` chỉ viết tiếng Việt. Mỗi tính năng thêm một dòng vào bảng của `README.md` và `docs/HISTORY.md`.

## Quy ước code
- Tiền: `decimal(18,0)` (VNĐ), làm tròn `Math.Round(x, 0)`. Ngày: `DateTime` (giờ máy chủ), so sánh theo `.Date`.
- Repo bật `core.autocrlf`: file trong thư mục làm việc dùng CRLF – giữ nguyên kiểu xuống dòng của file khi sửa (`I18n.cs` sửa bằng script thì đổi sang LF rồi trả lại CRLF). Script `.sh` luôn LF (`.gitattributes`).
- `ExecuteUpdateAsync` / SQL thô bỏ qua nhật ký thay đổi và webhook – chỉ dùng cho cập nhật hàng loạt có chủ đích.
- API di động đã có app cài trên máy người dùng: **không đổi hình dạng** endpoint cũ, thêm endpoint / trường mới.
- Luồng duyệt dùng chung `ApprovalService` (`ApprovalKind`), cấu hình ở `approval.policy`; chiết khấu báo giá dùng cơ chế riêng `PricingService`.

## Kiểm thử
- Unit test: `dotnet test tests/CRM.Web.Tests` (InMemory – không chạy được SQL thô, `ExecuteUpdate`, giao dịch; các phần đó kiểm thử trên SQL Server).
- Chạy thử: SQL Server tạm trong docker + `dotnet run --no-build --no-launch-profile` với `ConnectionStrings__CrmConnection`, `ASPNETCORE_URLS`; tài khoản dữ liệu mẫu `admin/Admin@123`, `manager/Manager@123`, `sales1/Sales@123`, `support1/Support@123` (support1 chỉ có trên DB tạo mới).
- Không cấu hình SMTP trên DB thử để không gửi email thật cho khách.
- App di động: `cd mobile && flutter analyze` (Flutter ở `D:\dev\flutter`).

## Triển khai lên site thật (chỉ khi người dùng yêu cầu)
1. Sao lưu `CRM_DB` trong container `healthtracker-db`: `BACKUP DATABASE ... WITH COMPRESSION, CHECKSUM` rồi `RESTORE VERIFYONLY ... WITH CHECKSUM`.
2. `docker compose -f docker-compose.shared-db.yml up -d --build`.
3. Kiểm tra `http://localhost:8100/health`, trạng thái healthy của `crm-web`, log không có lỗi, các trang menu trả 200.
- Chỉ commit khi được yêu cầu; đang ở `main` thì tạo nhánh trước. Không commit `mobile/android/key.properties` hay khoá ký app.
