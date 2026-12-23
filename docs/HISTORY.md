# Lịch sử xây dựng CRM

Tóm tắt các phiên bản, quyết định thiết kế và việc còn dở. Mục đích: ai (hoặc Claude ở tài khoản khác) đọc file này cùng `README.md` là làm tiếp được, không cần lịch sử chat.

## Bối cảnh

- Chủ dự án: PM mảng HRM/ERP, không chuyên code. CRM là một trong bộ ứng dụng tự xây (HRM, CRM, ERP, E-Procurement, Quản lý dự án, Sổ Sức Khỏe), cùng một khuôn: **ASP.NET Core MVC (CRM: .NET 10 từ 23/12/2026) + Razor + EF Core + SQL Server, chạy bằng Docker** trên máy Windows cá nhân.
- Đối tượng: đội kinh doanh B2B. Luồng chính: Lead → Khách hàng → Cơ hội → Báo giá / Phương án kinh doanh → Hợp đồng → Hoá đơn → Thanh toán, kèm chăm sóc, tiếp thị, KPI.
- Triển khai trên máy hiện tại theo **Phương án B**: dùng chung SQL Server của Sổ Sức Khỏe (container `healthtracker-db`, network `healthtracker_default`), login riêng `crm_app`, database `CRM_DB`, web `crm-web` ở cổng **8100**. Chạy/cập nhật bằng `run-crm-B.cmd`.
- Code quản lý bằng Git, sửa trong VS Code với Claude Code. Không có `CLAUDE.md` riêng cho repo này.

## Các phiên bản

| Ngày | Commit | Nội dung chính |
|---|---|---|
| 12/11/2026 | Khởi tạo | 3 vai trò (Quản trị, Quản lý KD, Nhân viên KD – sales chỉ thấy dữ liệu mình phụ trách). Dashboard, Lead (chuyển đổi thành khách hàng + liên hệ + cơ hội), Khách hàng, Người liên hệ, Cơ hội + Pipeline Kanban, Hoạt động, Sản phẩm, Báo giá (in/PDF), Người dùng. Docker PA A (SQL riêng) và PA B (dùng chung SQL) |
| 12/11 | Thêm ngôn ngữ | Song ngữ Việt / Anh (`I18n`), **danh mục dùng chung** (ngành, tỉnh/thành, nhóm SP, ĐVT, lý do thua…) quản lý trên giao diện, `CatalogService` có cache |
| 13/11 | Thêm Icon, Menu | Bộ icon SVG nội tuyến (`Icons.cs`); menu trái rút gọn chỉ còn icon, mở/thu từng nhóm, nhớ trạng thái trong trình duyệt |
| 13/11 | Phương án kinh doanh | PAKD: giá vốn – giá bán – chi phí – lợi nhuận; Nháp → Chờ duyệt → Đã duyệt / Bị từ chối (Quản lý duyệt, từ chối bắt buộc ý kiến); lập từ cơ hội hoặc báo giá. Bắt đầu có `SchemaUpgrader` |
| 13/11 | Hợp đồng → Hoá đơn → Thanh toán | Hợp đồng có lịch thanh toán theo đợt (% giá trị); ký hợp đồng → cơ hội chuyển Thắng. Hoá đơn theo đợt / theo hợp đồng / lẻ, số 8 chữ số theo ký hiệu; phát hành → công nợ. Phiếu thu tự cập nhật số đã thu & trạng thái hoá đơn, không sửa được (sai thì xoá lập lại). Sản phẩm thêm giá vốn, VAT, hãng, xuất xứ, bảo hành |
| 13/11 | Chỉnh sửa dạng grid | Bảng danh sách kéo thả đổi thứ tự cột, kéo mép đổi độ rộng, lưu theo trình duyệt; phân trang chọn số dòng |
| 13/11 | Thêm data | Trang **Dữ liệu mẫu** (chỉ Quản trị): sinh thêm 20/50/100/200 khách hàng kèm trọn chuỗi nghiệp vụ trong 12 tháng (`DemoDataGenerator`, nạp thêm, không xoá dữ liệu cũ) |
| 13/11 | Thêm mã code | Danh mục có cột **Mã** (tự gợi ý từ tên: "Hà Nội" → HN), duy nhất trong nhóm |
| 13/11 | File đính kèm | Đính kèm cho khách hàng, lead, cơ hội, báo giá, PAKD, hợp đồng, hoá đơn, phiếu thu, hoạt động, sản phẩm. Lưu đĩa ngoài `wwwroot` (tên GUID), quyền theo bản ghi gốc; volume Docker riêng |
| 13/11 | Thêm KPI | Giao chỉ tiêu tháng cho nhân viên (quý/năm = tổng tháng). 5 chỉ tiêu: doanh số, thu tiền, hợp đồng ký mới, khách hàng mới, hoạt động hoàn thành – thực tế tự lấy từ nghiệp vụ. Màu theo tiến độ thời gian của kỳ; dự báo từ pipeline trọng số |
| 14/11 | Deploy | Gói cài đặt cho máy khác không kèm mã nguồn (`deploy/build-package.ps1` → `dist/crm-x.y.z.zip`: image + SQL + install/backup/restore/uninstall). `Database:SampleCustomers` để cài mới với N khách hàng mẫu cố định. Script PA B tự đợi / khởi động SQL Server |
| 14/11 | Tiếp thị khách hàng | Chiến dịch theo kênh, ngân sách / chi phí / doanh số kỳ vọng; lập danh sách đối tượng từ phân khúc khách hàng hoặc lead (bỏ trùng, bỏ thiếu email/SĐT, loại người từ chối nhận tin); cập nhật trạng thái hàng loạt; xuất CSV; gắn lead / cơ hội với chiến dịch → phễu, chi phí/lead, ROI |
| 14/11 | Add data Campaign | Nạp chiến dịch mẫu trên dữ liệu đang có (giao diện hoặc `dotnet CRM.Web.dll --seed-marketing [n]`) |
| 16/11 | Thêm docs | Thêm thư mục `docs` (bản đầu chép nhầm lịch sử của Sổ Sức Khỏe – đã viết lại thành file này) |
| 16/11 | *(chưa commit)* Khách hàng 360° | Trang chi tiết khách hàng viết lại thành 7 tab: Tổng quan, Dòng thời gian, Bán hàng, Hợp đồng & tài chính, Sản phẩm đã mua, Liên hệ & tiếp thị, Tài liệu. **Điểm sức khỏe 0–100**, mục **Cần chú ý**, dòng thời gian hợp nhất có lọc, biểu đồ xuất HĐ – thu tiền 12 tháng. Không đổi database |
| 20–21/11 | Thông báo popup; tính năng tiêu chuẩn & nâng cao | Thông báo popup; PDF báo giá / hợp đồng / đề nghị thanh toán; tra cứu MST và cảnh báo trùng; SLA & giờ làm việc; form thu lead website (UTM, đồng ý); dự báo doanh số theo nhóm; điểm sức khoẻ khách hàng toàn danh mục; dữ liệu mẫu mở rộng |
| 21/11 | Phân quyền báo cáo | Cho phép / chặn từng báo cáo theo vai trò hoặc người dùng kèm vùng dữ liệu (của mình / đơn vị / chỉ định / toàn hệ thống) và quyền xuất Excel |
| 24/11 | Kịch bản nghiệp vụ | Trang `/Scenarios`: các luồng nghiệp vụ từng bước, tài khoản nên dùng, chứng từ mẫu đang ở đúng bước (`Infrastructure/Scenarios.cs`) |
| 24/11 | Báo cáo chuẩn & động | 27 báo cáo chuẩn có biểu đồ cột / đường / tròn và drill-down; trình dựng báo cáo không cần SQL; gửi báo cáo định kỳ qua email (mỗi người nhận theo vùng dữ liệu của mình) |
| 24/11 | Khách hàng thân thiết | Tích điểm theo phiếu thu, hạng thành viên, hết hạn điểm, đổi / điều chỉnh điểm, báo cáo theo hạng (`Infrastructure/Loyalty.cs`) |
| 26/11 | Sức khoẻ đội ngũ & cảnh báo phản hồi | Trang sức khoẻ quy trình & dữ liệu, cảnh báo phản hồi / liên hệ lead trễ hạn |
| 28/11 | Tích hợp, dữ liệu cá nhân, quan hệ, hành trình, bán thêm | REST API `/api/v1` + khóa API + webhook (`Integration.cs`); đồng ý / yêu cầu chủ thể / ẩn danh hoá / che SĐT (`Privacy.cs`); sơ đồ quan hệ + hội đồng mua hàng (`RelationshipMap.cs`); hành trình tự động có theo dõi mở / bấm (`Journeys.cs`); gợi ý bán thêm (`Upsell.cs`) |
| 28/11 | Mẫu chứng từ Word | Mẫu `.docx` trộn trường cho 7 loại chứng từ, xuất Word / PDF (LibreOffice trong image), lưu vào tài liệu, gửi email, trộn hàng loạt (`WordMerge.cs`, `DocumentData.cs`) |
| 03/12 | Lịch thanh toán tự động | Hợp đồng N kỳ: tự lập / phát hành hoá đơn, đề nghị thanh toán, nhắc trước hạn / quá hạn, tự ghi hoặc nhắc phiếu thu, gửi phiếu thu (`PaymentPlans.cs`) |
| 03/12 | Kịch bản & sổ tay | Kịch bản nghiệp vụ thêm 7 luồng (lịch thanh toán, chứng từ Word, quan hệ & bán thêm, hành trình & thân thiết, báo cáo, tích hợp, dữ liệu cá nhân); thêm `src/CRM.Web/Guide/SO-TAY-HUONG-DAN.md`; cập nhật README và file này |
| 03/12 | Trang Hướng dẫn sử dụng | Menu Tổng quan → **Hướng dẫn sử dụng** (`GuideController`): hiển thị sổ tay ngay trong ứng dụng (Markdown nhúng vào assembly, dựng bằng Markdig), có mục lục, tìm kiếm không dấu và in. Sửa file `.md` rồi build lại là trang cập nhật; chỉ có bản tiếng Việt (theo yêu cầu) |
| 03/12 | Hướng dẫn theo phân hệ | `/Guide` chuyển thành hướng dẫn **theo phân hệ** (8 nhóm khớp menu trái, ~55 nghiệp vụ, nội dung trong `Guide/GuideContent.cs`): mỗi nghiệp vụ gắn mức **Quan trọng / Thường dùng / Nâng cao**, ai dùng, dùng để làm gì, vì sao quan trọng, các bước, lưu ý, nút mở chức năng; nghiệp vụ người dùng chưa có quyền được làm mờ; tìm kiếm không dấu phía máy chủ. Sổ tay đầy đủ chuyển sang `/Guide/Handbook`. |
| 07/12 | Ứng dụng di động | App Flutter (Android) trong `mobile/`: đăng nhập bằng tài khoản CRM, trang chủ, kinh doanh, công việc, hỗ trợ, màn hình quản lý. Thêm xác thực `Mobile` (token DataProtection 30 ngày, không đổi CSDL), `/api/mobile/v1`, `/api/v1` nhận thêm token di động và che SĐT / email theo cấu hình bảo vệ dữ liệu. |
| 23/12 | Nâng lên .NET 10 (LTS) | .NET 8 hết hỗ trợ từ 10/11/2026. `net8.0` → `net10.0`, EF Core 8.0.10 → 10.0.16, image Docker `sdk/aspnet:8.0` → `10.0` (nền đổi từ Debian sang Ubuntu 24.04). Không cần sửa mã; schema nâng cấp từ bản sao dữ liệu thật giống hệt CSDL tạo mới; hồi quy 75 trang menu × 4 vai trò, xuất PDF / Excel / Word, API di động đều đạt. |
| 23/12 | Khách hàng cá nhân (B2C) | Khách hàng có **loại hình** Doanh nghiệp / Cá nhân (`Customer.Kind`, mặc định Doanh nghiệp cho dữ liệu cũ) và trường cá nhân: giới tính, ngày sinh, số CCCD / hộ chiếu (không trùng, che theo cấu hình bảo vệ dữ liệu, có ghi nhật ký khi bấm Hiện, xoá khi ẩn danh). Form đổi ô theo loại hình; danh sách lọc theo loại hình và **sinh nhật 7 / 30 ngày tới**; lead không có tên công ty chuyển thành khách cá nhân. Nhập Excel, API, báo cáo (`vw_Customers`), trộn mẫu Word (`{{DinhDanh}}`, `{{SoCCCD}}`, `{{NgaySinh}}`…) và app di động hỗ trợ trường mới. Sửa kèm: khối **Lịch sử thay đổi** và trang Nhật ký giờ cũng che SĐT / email / CCCD với vai trò bị che (trước đó hiện nguyên). |
| 23/12 | Vận hành ổn định | Site đã ngừng khoảng 2 tuần mà không ai biết vì `healthtracker-db` không có chính sách tự khởi động lại. Thêm `restart: unless-stopped` cho CSDL (compose của HealthTracker); `GET /health` + `HEALTHCHECK` trong image; `UptimeWorker` ghi nhịp 5 phút, báo quản trị khi vừa ngừng > 15 phút; tác vụ Task Scheduler sao lưu hằng ngày (giữ 14 ngày, chép ra `D:\Backups\CRM`) và giám sát 10 phút tự bật lại container (`deploy\ops`). |
| 23/12 | Chuẩn hoá CCCD, nút Hiện CCCD trên app | Kiểm thử nhập Excel phát hiện CCCD viết khác nhau (`079 192.000 555` / `079192000555`) không bị coi là trùng. Thêm `CustomerUi.NormalizeIdNumber` (bỏ dấu cách, dấu chấm, gạch ngang; chữ in hoa) dùng chung cho form, API, nhập Excel và khoá kiểm tra trùng. App di động: CCCD bị che có nút **Hiện** (có ghi nhật ký) như SĐT / email. |
| 23/12 | Hành trình sinh nhật khách cá nhân | Điểm bắt đầu mới **Sinh nhật khách hàng cá nhân** (đúng ngày hoặc trước N ngày ≤ 30, mỗi năm một lần, không bắt buộc email, bỏ qua khách Ngừng giao dịch, 29/2 tính vào 28/2). Bước mới **Tặng điểm thưởng** (dùng `LoyaltyService.AdjustAsync`, có hạn như điểm tích, bỏ qua khi chương trình tắt). Biến trộn `{{Tuoi}}`, `{{NgaySinh}}`. Mẫu dựng sẵn **Chúc mừng sinh nhật khách hàng**: tặng 200 điểm → email chúc mừng → giao việc gọi điện. |
| 23/12 | Hộp thư hợp nhất, định danh xuyên kênh, 360° có trao đổi | Bảng `ChannelIdentities` (danh tính theo kênh, tự nhận diện theo email / SĐT, gắn tay được), `Conversations`, `ConversationMessages`. Trang **Hộp thư** (`/Inbox`): lọc theo hộp / kênh, trả lời qua đúng kênh, ghi chú nội bộ, phân công, trạng thái, hạn phản hồi đầu tiên, tạo lead / phiếu hỗ trợ; nhân viên KD chỉ thấy cuộc được giao hoặc của khách mình phụ trách. **Chat website**: `wwwroot/js/crm-chat.js` + `/chat/frame` (iframe, giới hạn 30 lượt / phút / IP, ô bẫy, khách nhận diện bằng mã bí mật – CSDL lưu mã băm). **Email**: công tắc đưa email mới vào Hộp thư (mặc định vẫn tạo phiếu); thư trả lời có mã `[HT-…]` luôn ghép đúng cuộc. Khách hàng 360°: kênh liên lạc, nhóm **Trao đổi** (cuộc trò chuyện + email đã gửi). Xuất / ẩn danh dữ liệu cá nhân gồm cả tin nhắn và danh tính. Zalo / Facebook / SMS có trong danh sách kênh, chưa kết nối. |
| 24/12 | Phân khúc RFM | `Infrastructure/Rfm.cs`: từ hoá đơn đã phát hành tính R (ngày từ lần mua gần nhất), F (số hoá đơn), M (tổng giá trị) trong kỳ (mặc định 12 tháng), chấm 1–5 theo thứ hạng và xếp 8 nhóm (VIP, Trung thành, Tiềm năng trung thành, Khách mới, Cần chú ý, Có nguy cơ rời bỏ, Không thể để mất, Ngủ đông). Lưu `Customer.RfmSegment/RfmScore` mỗi giờ (cập nhật thẳng CSDL, không ghi nhật ký thay đổi / webhook). Trang **Phân khúc RFM** (`/Rfm`) với gợi ý hành động; lọc RFM ở danh sách khách hàng, đối tượng hành trình và chiến dịch; mẫu hành trình theo nhóm; huy hiệu trên khách hàng 360°; cột trong `vw_Customers`, API. |
| 24/12 | Khuyến mãi & voucher | Bảng `Promotions`, `Vouchers` (mã duy nhất; `CustomerId` null = mã chung), `VoucherRedemptions` (Reserved / Used, gắn báo giá hoặc hoá đơn). `Infrastructure/Vouchers.cs` kiểm tra mã (thu hồi, thời gian, hạn, chủ mã, đơn tối thiểu, tổng lượt, lượt mỗi khách – không tính chứng từ đang sửa) và áp vào `Quote` / `Invoice` qua cột mới `VoucherCode`, `VoucherDiscount`: giảm sau chiết khấu %, trước VAT; mã không hợp lệ thì vẫn lưu chứng từ nhưng bỏ mã và báo lý do. Vòng đời: lưu nháp → giữ chỗ; chấp nhận báo giá / phát hành hoá đơn → đã dùng; từ chối / huỷ / xoá → trả lại lượt. Không tính vào phê duyệt chiết khấu; nhân bản báo giá không chép mã; tạo hợp đồng từ báo giá giữ đúng tỷ lệ giảm. Hiện trên chi tiết, PDF, email, trộn Word (`MaVoucher`, `GiamVoucher`), view báo cáo. Trang `/Promotions` (quản lý): thống kê, mã chung, phát mã cá nhân cho khách / nhóm RFM, thu hồi. Bước hành trình mới **Tặng voucher** + biến `{{MaVoucher}}`, `{{GiaTriVoucher}}`, `{{HanVoucher}}`. |

## Quyết định thiết kế (và lý do)

- **Monolith MVC, Razor Views, Bootstrap 5**: một project, dễ học, không tách frontend. Biểu đồ vẽ bằng CSS/HTML thuần (không dùng thư viện chart) để không phụ thuộc CDN.
- **`EnsureCreated` + `SchemaUpgrader`** thay vì EF Migrations: `EnsureCreated` không thêm bảng vào DB đã có, nên mỗi tính năng có bảng/cột mới phải thêm một bước SQL vào `Data/SchemaUpgrader.cs` (kiểm tra tồn tại trước, chạy lại nhiều lần vẫn an toàn). **Quên bước này thì DB cũ sẽ lỗi khi chạy bản mới.**
- **Phân quyền tự xây** bằng cookie auth + 3 vai trò. Dữ liệu có người phụ trách (`IOwned`): nhân viên KD chỉ thấy của mình (`VisibleTo`, `CanAccess`); Quản lý / Quản trị thấy hết. Trang 360° coi như ai xem được khách hàng thì xem được toàn bộ dữ liệu liên quan.
- **Đa ngôn ngữ bằng từ điển trong code** (`Infrastructure/I18n.cs`): chuỗi tiếng Việt chính là khoá; thiếu bản dịch thì hiện tiếng Việt. Định dạng số/ngày luôn vi-VN, chỉ đổi ngôn ngữ giao diện. Thêm chuỗi mới nhớ thêm bản dịch tiếng Anh.
- **Danh mục lưu giá trị là tên tiếng Việt** (không lưu Id) để dữ liệu cũ không mất khi đổi/xoá mục danh mục; hiển thị qua `Catalogs.Text(...)` theo ngôn ngữ.
- **Tiền VNĐ `decimal(18,0)`**, khoá ngoại `ON DELETE NO ACTION`; xoá bị chặn khi đã có dữ liệu liên quan, khách hàng thì chuyển sang "Ngừng giao dịch".
- **Chứng từ**: hoá đơn chỉ huỷ được khi chưa thu tiền; phiếu thu không sửa. Công nợ = hoá đơn đã phát hành − đã thu; quá hạn theo hạn thanh toán.
- **KPI** tính thực tế cho **người phụ trách** (thu tiền: ưu tiên người phụ trách hợp đồng → hoá đơn → người lập phiếu); điểm tổng = trung bình % hoàn thành, mỗi chỉ tiêu tối đa 150%.
- **Khách hàng 360°**: logic ở `Infrastructure/Customer360Service.cs`; điểm sức khỏe là hàm thuần C# `CustomerHealth.Evaluate` (tương tác gần đây 30, thanh toán đúng hạn 25, doanh thu 12 tháng 20 – lấy max(hoá đơn, cơ hội thắng), cơ hội đang mở 15, chăm sóc đúng hẹn 10; ≥ 70 Tốt, 40–69 Cần chú ý, < 40 Rủi ro). Khách "Ngừng giao dịch" không bị cảnh báo lâu không tương tác.
- **Dữ liệu mẫu** sinh bằng chạy qua nghiệp vụ thật, seed cố định để lần nào cũng giống nhau; luôn là nạp thêm.
- **Đặt tên tách biệt** với các app khác: project `crm`, container `crm-web` / `crm-sqlserver`, DB `CRM_DB`, login `crm_app`, cổng 8100 / 1435.
- **API dùng scheme xác thực riêng** (`ApiKeyAuthHandler`, header `Bearer crm_…`), không dùng cookie. Khóa chỉ lưu băm SHA-256, chạy với quyền + vùng dữ liệu của người dùng gắn khóa; handler dùng DI scope riêng để `BranchScope` của request không bị khởi tạo bằng người dùng chưa xác thực.
- **Webhook thu thập sự kiện ngay trong `CrmDbContext.SaveChanges`** (`WebhookEvents.Collect` → `Enqueue` sau khi lưu để có Id); bỏ qua khi `SuppressAudit` (nạp dữ liệu hàng loạt) và bỏ qua thay đổi kỹ thuật của khách hàng (điểm sức khoẻ, điểm thưởng).
- **Dữ liệu cá nhân: ẩn danh hoá thay vì xóa** để giữ chứng từ kế toán; đồng ý (`ConsentRecord`) chỉ thêm, không sửa / xóa. Trạng thái hiện tại = bản ghi mới nhất theo mục đích.
- **Hành trình dùng quét định kỳ** (5 phút) để đưa đối tượng vào, không gắn sự kiện: đơn giản, chịu được sự cố; chống trùng bằng bảng `JourneyEnrollments`. Email hành trình lưu trong giao dịch để tác vụ gửi email không đọc được thư khi nội dung (mã theo dõi) chưa đủ.
- **Mẫu Word**: thay biến theo từng nút văn bản của đoạn (chịu được Word tách biến thành nhiều đoạn định dạng), nhân dòng bảng theo tiền tố `Dong.` / `Moc.`; PDF qua LibreOffice (`soffice --headless`, tối đa 2 lượt đồng thời, hết thời gian 90 giây).
- **Lịch thanh toán**: trạng thái từng kỳ suy ra từ hoá đơn (không lưu trùng); hợp đồng có lịch thì bỏ qua bộ lập hoá đơn định kỳ cũ; phiếu thu tự ghi lấy ngày thu = hạn thanh toán; không kết nối ngân hàng nên phiếu thu chỉ tự ghi khi nhân viên chọn chế độ thu tự động.

## Bài học khi vận hành

- PA B phụ thuộc container SQL của Sổ Sức Khỏe: nếu container đó dừng, CRM không lên. Script deploy đã tự đợi tối đa 60 giây và hỏi khởi động container đang dừng.
- Sửa code xong phải **chạy lại `run-crm-B.cmd`** (build lại image) thì `crm-web` mới có bản mới.
- Trên máy này, Git Bash tự đổi đường dẫn khi gọi `docker exec ... /opt/...` → thêm `MSYS_NO_PATHCONV=1` (hoặc chạy từ PowerShell). Máy không cài Python.
- Muốn thử tính năng có dữ liệu đầy đủ mà không đụng DB thật: chạy app trỏ vào một database tạm (ví dụ `CRM_360TEST`, `crm_app` có quyền tạo DB), nạp dữ liệu mẫu ở trang Dữ liệu mẫu, kiểm tra xong thì xoá DB tạm.
- DB thật `CRM_DB` (tại 16/11/2026) chưa có hợp đồng / hoá đơn / thanh toán, nên các phần tài chính, KPI thu tiền, sản phẩm đã mua còn trống.
- Trong biểu thức `ExecuteUpdate` / `ExecuteDelete` của EF, `DateTime.Now` bị dịch thành `GETDATE()` (giờ máy chủ SQL, container là UTC) → luôn gán ra biến cục bộ trước rồi truyền vào.
- Khi thử tính năng: test app (`CRM.Web.exe`) còn chạy sẽ khoá file làm `dotnet build` báo lỗi MSB3021 → tắt tiến trình trước khi build; dọn container / DB thử sau khi xong.
- Gọi `curl` từ Git Bash trên Windows với tiếng Việt trong tham số dòng lệnh sẽ bị lỗi mã hoá (hiện dấu `?`) → dùng `--data-binary @file` (UTF-8) khi thử API.
- Triển khai phải **sao lưu `CRM_DB` trước**, rồi `docker compose -f docker-compose.shared-db.yml up -d --build`, đợi trang đăng nhập 200, kiểm tra bảng mới trong DB. Image có LibreOffice nên build lâu hơn và nặng ~840 MB.

## Việc còn dở / ý tưởng tiếp theo

1. Chuyển sang **EF Core Migrations** thay cho `SchemaUpgrader`.
2. **Unit test** (xUnit) cho `CustomerHealth`, `KpiService`, `CatalogCode`, tính tiền hợp đồng / hoá đơn.
3. Thêm `CLAUDE.md` (quy tắc khi sửa code: luôn thêm bước `SchemaUpgrader`, bản dịch `I18n`, icon trong `Icons.cs`).
4. Ý tưởng tiếp theo: Zalo OA / ZNS + SMS brandname gửi thật, tổng đài (click-to-call), hoá đơn điện tử + kế toán, đối soát ngân hàng để tự ghi phiếu thu, ký số báo giá / hợp đồng, luồng duyệt nhiều cấp dùng chung, ứng dụng di động / PWA, trợ lý AI; gia hạn hợp đồng tự sao chép lịch thanh toán; báo cáo chuẩn cho lịch thu tiền.

## Tài liệu liên quan

- `README.md`: tính năng, cấu trúc, cách chạy, Docker PA A/B, đóng gói cài đặt.
- `src/CRM.Web/Guide/SO-TAY-HUONG-DAN.md`: sổ tay hướng dẫn sử dụng theo từng nghiệp vụ và vai trò (cùng nội dung với trang Kịch bản nghiệp vụ trong ứng dụng).
- `deploy/package/HUONG-DAN.txt`, `HUONG-DAN-CAI-DAT.html`: hướng dẫn cài cho máy khác.
