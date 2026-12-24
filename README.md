# CRM System — ASP.NET Core 10 MVC + SQL Server

Hệ thống quản lý quan hệ khách hàng (CRM) cơ bản cho đội kinh doanh B2B: từ lead → khách hàng → cơ hội → báo giá → chốt hợp đồng, kèm lịch chăm sóc và dashboard doanh số.

> Hướng dẫn sử dụng: [`src/CRM.Web/Guide/SO-TAY-HUONG-DAN.md`](src/CRM.Web/Guide/SO-TAY-HUONG-DAN.md) · Lịch sử và quyết định thiết kế: [`docs/HISTORY.md`](docs/HISTORY.md)

## 1. Tính năng

| Module | Chức năng chính |
|---|---|
| Đăng nhập & phân quyền | 3 vai trò: Quản trị, Quản lý kinh doanh, Nhân viên kinh doanh. Sales chỉ thấy dữ liệu mình phụ trách; Quản lý/Quản trị thấy toàn bộ và phân công người phụ trách |
| Dashboard | Pipeline đang mở (tổng & trọng số theo xác suất), doanh số thắng trong tháng, tỷ lệ thắng, lead mới 30 ngày và tỷ lệ chuyển đổi, pipeline theo giai đoạn, doanh số 6 tháng, lead theo nguồn, cơ hội sắp chốt, việc cần làm |
| Lead | Quản lý khách hàng tiềm năng theo nguồn, mức độ (nóng/ấm/lạnh), trạng thái; **chuyển đổi lead** thành khách hàng + người liên hệ + cơ hội (gợi ý khách trùng tên, chuyển luôn lịch sử chăm sóc) |
| Khách hàng | Doanh nghiệp (B2B: MST, ngành, quy mô) hoặc **cá nhân** (B2C: giới tính, ngày sinh, CCCD, lọc sinh nhật 7 / 30 ngày tới), phân loại (tiềm năng/khách hàng/đối tác), kiểm tra trùng mã, MST, CCCD |
| **Khách hàng 360°** | Trang chi tiết khách hàng gom mọi dữ liệu: 6 chỉ số (doanh thu lũy kế, công nợ/quá hạn, pipeline, đã thắng & tỷ lệ thắng, hợp đồng, tương tác gần nhất); **điểm sức khỏe 0–100** từ 5 yếu tố (tương tác gần đây, thanh toán đúng hạn, doanh thu 12 tháng, cơ hội đang mở, chăm sóc đúng hẹn); **Cần chú ý** (hoá đơn quá hạn, việc quá hạn, cơ hội trễ hạn chốt, báo giá sắp/đã hết hiệu lực, đợt thanh toán đến hạn chưa xuất HĐ, hợp đồng sắp kết thúc, sinh nhật người liên hệ, lâu không tương tác); **dòng thời gian hợp nhất** theo tháng, lọc Chăm sóc / Bán hàng / Tài chính / Tiếp thị; tab Bán hàng (cơ hội, báo giá, PAKD), Hợp đồng & tài chính (biểu đồ xuất HĐ – thu tiền 12 tháng, đợt thanh toán, hoá đơn, phiếu thu, thời gian thanh toán TB), Sản phẩm đã mua, Liên hệ & tiếp thị (lead gốc, chiến dịch), Tài liệu. Logic: `Infrastructure/Customer360Service.cs` |
| Người liên hệ | Nhiều liên hệ mỗi khách hàng, đánh dấu liên hệ chính |
| Cơ hội bán hàng | 4 giai đoạn mở + Thắng/Thua, xác suất mặc định theo giai đoạn, bắt buộc lý do thua; **Pipeline Kanban** đổi giai đoạn ngay trên thẻ; thắng cơ hội tự nâng khách tiềm năng thành khách hàng |
| Hoạt động | Cuộc gọi, cuộc họp, email, công việc; lọc hôm nay / quá hạn / đã xong; hoàn thành kèm kết quả; timeline trên từng khách hàng, lead, cơ hội |
| Tiếp thị khách hàng | Chiến dịch theo kênh (Email, SMS, Zalo, mạng xã hội, sự kiện, telesales, webinar), ngân sách / chi phí thực tế / doanh số kỳ vọng, nội dung thông điệp; **lập danh sách đối tượng** từ phân khúc khách hàng (phân loại, ngành, tỉnh, phụ trách) hoặc lead (trạng thái, mức độ, nguồn): tự bỏ trùng, bỏ người thiếu email/SĐT theo kênh, loại người đã từ chối nhận tin; cập nhật trạng thái tiếp cận hàng loạt (tùy chọn ghi vào lịch sử chăm sóc); xuất CSV; gắn lead / cơ hội với chiến dịch (chuyển đổi lead giữ nguyên chiến dịch) → phễu, tỷ lệ phản hồi, chi phí / lead, doanh số thắng, ROI |
| Sản phẩm / dịch vụ | Danh mục, đơn vị tính, đơn giá (Quản lý cập nhật) |
| Báo giá | Nhiều dòng sản phẩm, chiết khấu từng dòng + chiết khấu chung, VAT 0/5/8/10%, tính tiền trực tiếp trên form; gửi → khách chấp nhận (tự cập nhật giá trị & giai đoạn cơ hội) / từ chối; nhân bản; in / lưu PDF |
| Người dùng | Tạo tài khoản, vai trò, khóa/mở, thống kê số lead/cơ hội/khách hàng đang phụ trách |
| Hợp đồng, hoá đơn, thanh toán | Hợp đồng có đợt thanh toán theo %, ký → cơ hội thắng; hoá đơn theo đợt / hợp đồng / lẻ, phát hành → công nợ; phiếu thu cập nhật trạng thái hoá đơn; gia hạn và chu kỳ thanh toán định kỳ (MRR / ARR) |
| **Lịch thanh toán tự động** | Hợp đồng nhiều tháng (vd. 12 kỳ): mỗi kỳ tự lập / phát hành hoá đơn, gửi đề nghị thanh toán, nhắc trước hạn / quá hạn, tự ghi hoặc nhắc phiếu thu, gửi phiếu thu cho khách; trang tổng quan lịch thu. Logic: `Infrastructure/PaymentPlans.cs` |
| **Mẫu chứng từ Word & PDF** | Mẫu `.docx` có trường trộn `{{Bien}}` và dòng bảng lặp `{{Dong.*}}` cho 7 loại chứng từ; xuất Word / PDF (LibreOffice), lưu vào tài liệu, gửi email, trộn hàng loạt ra ZIP. Logic: `WordMerge.cs`, `DocumentData.cs` |
| Hỗ trợ & SLA | Phiếu hỗ trợ (điện thoại, email, cổng khách hàng), chính sách SLA theo giờ làm việc, kho kiến thức, khảo sát NPS, điểm sức khoẻ khách hàng |
| Tiếp thị nâng cao | Form thu lead website (UTM, đồng ý xử lý dữ liệu), chấm điểm và tự phân bổ lead, **hành trình tự động** nhiều bước (email → chờ → điều kiện → giao việc) có theo dõi mở / bấm; dự báo doanh số theo nhóm |
| Khách hàng thân thiết | Tích điểm theo phiếu thu, hạng thành viên, hết hạn điểm, đổi / điều chỉnh điểm, báo cáo theo hạng; **đổi điểm lấy voucher** (nhân viên đổi giúp hoặc khách tự đổi trên cổng khách hàng, xem điểm / hạng / voucher / lịch sử điểm), thu hồi voucher chưa dùng thì hoàn điểm |
| **Hộp thư hợp nhất** | `/Inbox`: chat website (đoạn mã nhúng) và email trong một hộp thư; tự nhận diện người gửi theo email / SĐT và gom về cùng khách hàng trên mọi kênh; trả lời đúng kênh, ghi chú nội bộ, phân công, hạn phản hồi, tạo lead / phiếu; lịch sử trao đổi trên khách hàng 360° |
| **Phân khúc RFM** | `/Rfm`: tự xếp khách vào 8 nhóm theo lần mua gần nhất, số lần mua, giá trị mua (tính lại mỗi giờ); gợi ý hành động từng nhóm, tạo hành trình theo nhóm, lọc đối tượng chiến dịch / hành trình và danh sách khách hàng theo nhóm |
| **Đối soát ngân hàng** | `/BankRecon`: nhập sao kê Excel / CSV (tự nhận dòng tiêu đề và cột, số tiền kiểu Việt Nam, chống nhập trùng), tự gợi ý hoá đơn / khách hàng theo số hoá đơn, số hợp đồng, mã khách, mã số thuế, tên người chuyển và số tiền (điểm tin cậy); ghi phiếu thu từng khoản hoặc hàng loạt, chọn tay, bỏ qua; hoá đơn có nội dung chuyển khoản gợi ý |
| **Hạn mức tín dụng & duyệt nhiều cấp** | Hạn mức công nợ và số ngày quá hạn tối đa từng khách; vượt thì chặn (hoặc cảnh báo) phát hành hoá đơn / chốt báo giá cho tới khi được duyệt. `/Approvals`: luồng duyệt dùng chung nhiều cấp theo ngưỡng số tiền (quản lý đơn vị / quản trị / người cụ thể) cho ký hợp đồng và vượt hạn mức, uỷ quyền khi vắng, hộp "Chờ tôi duyệt" gộp cả chiết khấu báo giá, báo cáo hạn mức |
| **Báo giá trên cổng khách hàng** | Khách xem báo giá đã gửi, ký chấp nhận (họ tên, chữ ký tay, OTP email) hoặc từ chối kèm lý do; tự chuyển trạng thái, cập nhật cơ hội, voucher, kiểm tra hạn mức; lưu bằng chứng ký trên báo giá |
| **Chương trình giới thiệu** | `/Referrals`: mã giới thiệu = mã khách hàng, ghi trên lead / khách hàng; khách mới thanh toán lần đầu → thưởng điểm / voucher cho người giới thiệu, voucher chào mừng cho khách mới; doanh thu từ giới thiệu, người giới thiệu nhiều nhất; mục giới thiệu trên cổng |
| **Khiếu nại & đổi trả** | `/Complaints`: khiếu nại gắn hoá đơn / thiết bị / phiếu hỗ trợ (chuyển từ phiếu), loại, mức độ, hạn xử lý, nguyên nhân gốc; hàng trả theo dòng hoá đơn và gợi ý số tiền hoàn; hoàn tiền bằng phiếu chi qua luồng duyệt nhiều cấp; đổi thiết bị (giữ / làm mới bảo hành); bù voucher; nhắc quá hạn; thống kê theo loại, sản phẩm (tỷ lệ trên số bán ra), thời gian xử lý, tiền hoàn; khách xem trên cổng |
| **Hợp đồng dịch vụ có SLA** | Hợp đồng có số lần bảo trì / năm và chính sách SLA; gắn thiết bị vào hợp đồng → phiếu hỗ trợ của thiết bị (kể cả gửi từ cổng) tự gắn hợp đồng và áp SLA hợp đồng; đếm lần bảo trì theo năm hợp đồng, báo khi vượt; thiết bị chuyển sang hợp đồng gia hạn khi ký; lọc thiết bị hết bảo hành chưa có hợp đồng dịch vụ |
| **Đối thủ cạnh tranh** | `/Competitors`: danh mục đối thủ (sản phẩm, điểm mạnh / yếu, cách đối phó); ghi đối thủ và giá chào trên từng cơ hội, chọn đối thủ thắng khi cơ hội thua; phân tích số cơ hội đụng độ, tỷ lệ thắng, giá trị thua, chênh giá so với mình, lý do thua theo đối thủ |
| **Đơn hàng & giao hàng** | `/Orders`: đơn hàng lập từ báo giá đã chấp nhận / hợp đồng đã ký / nhập tay, xác nhận để giữ hàng, cảnh báo thiếu hàng, giao nhiều đợt (`/Deliveries`: chờ xuất kho → đang giao → khách đã nhận, in phiếu giao, đính kèm biên bản ký nhận), lập hoá đơn theo phần đã giao (không vượt số lượng đặt), đóng / hủy đơn, theo dõi giao trễ; app di động: danh sách cần giao, ghi đã giao kèm ảnh |
| **Mua hàng & nhà cung cấp** | `/Suppliers`, `/Purchases`: nhà cung cấp (hạn thanh toán), đơn mua hàng duyệt nhiều cấp theo giá trị (`ApprovalKind.Purchase`), in đơn đặt hàng, nhận hàng nhiều đợt tự ghi phiếu nhập kho (giá vốn bình quân theo giá mua), đóng / hủy đơn, phiếu chi trả nhà cung cấp, công nợ phải trả và quá hạn, gợi ý đặt hàng từ hàng dưới tồn tối thiểu (tính cả hàng đang về) |
| **Hàng trả nhập kho** | Khiếu nại có hàng trả là hàng hoá: nhập lại kho (chọn kho hàng tốt / kho hàng lỗi, không vượt số lượng trả), xuất kho hàng đổi cho khách; phiếu kho gắn khiếu nại |
| **Dự báo dòng tiền** | `/CashFlow`: 13 tuần / 6 tháng; tiền vào từ hoá đơn còn nợ (quá hạn theo tỷ lệ ước thu), lịch thu / đợt thanh toán hợp đồng, đơn hàng chưa lập hoá đơn, (tuỳ chọn) cơ hội theo xác suất; tiền ra cho nhà cung cấp (hàng đã nhận, đơn đang về), chi phí / hoàn tiền đã duyệt, chi cố định hàng tháng, khoản nhập tay; số dư tự cập nhật theo thu / chi thực tế; xem từng khoản; cảnh báo quản lý khi dự báo âm |
| **Trả hàng nhà cung cấp** | Phiếu kho loại Trả hàng NCC (TN-…) theo đơn mua (giá mặc định = giá mua, không trả vượt số đã nhận) hoặc trả chung: xuất kho và giảm công nợ phải trả theo giá trị hàng trả (gồm VAT); ghi nhà cung cấp hoàn tiền (phiếu chi âm) |
| **Báo cáo kho & lãi gộp** | Nhóm báo cáo "Kho & mua hàng": nhập – xuất – tồn theo kỳ, hàng chậm luân chuyển (giá trị tồn, số ngày không xuất, số ngày tồn đủ bán), lãi gộp theo hàng hoá / nhóm hàng / nhân viên (trừ chi phí bán hàng), mua hàng theo nhà cung cấp (giao đúng hẹn); giá vốn chốt lúc phát hành hoá đơn; báo cáo có giá vốn cần quyền "Xem giá vốn, lãi gộp, lợi nhuận" |
| **Tồn kho** | `/Stock`: nhiều kho, tồn / đang giữ / khả dụng, tồn tối thiểu, phiếu nhập kho (giá vốn bình quân gia quyền), xuất khác, kiểm kê (ghi chênh lệch), chuyển kho, hủy phiếu bằng bút toán đảo, thẻ kho; tồn khả dụng hiện trên báo giá và đơn hàng; tra tồn trên app di động |
| **Chăm sóc định kỳ** | `/Care`: chu kỳ liên hệ theo từng khách, hạng thành viên, nhóm RFM hoặc mặc định; hạn chăm sóc tính từ hoạt động đã hoàn thành gần nhất; tự giao việc "Chăm sóc định kỳ" trước hạn cho người phụ trách; ghi nhận liên hệ nhanh trên trang, hồ sơ khách và app di động (Việc gấp) |
| **Chi phí bán hàng** | `/Expenses`: phiếu chi phí (tiếp khách, đi lại, lưu trú, quà tặng, sự kiện, tài liệu) gắn khách / cơ hội, ảnh hoá đơn đính kèm, duyệt nhiều cấp theo số tiền (`ApprovalKind.Expense`), ghi đã thanh toán; báo cáo lợi nhuận theo khách sau chi phí bán hàng; khai và chụp hoá đơn trên app di động |
| **Bảo hành & bảo trì** | `/Assets`: thiết bị của khách (serial, hạn bảo hành, chu kỳ bảo trì) tự tạo khi phát hành hoá đơn hàng hoá có bảo hành / bảo trì; giao việc bảo trì trước hạn, báo sắp hết bảo hành, lịch sử bảo trì; khách xem và gửi yêu cầu bảo hành trên cổng |
| **Khuyến mãi & voucher** | `/Promotions`: chương trình giảm % (có trần) hoặc số tiền, đơn tối thiểu, thời gian, tổng lượt và lượt mỗi khách; mã chung hoặc mã cá nhân phát theo khách / nhóm RFM / bước hành trình "Tặng voucher" (chèn `{{MaVoucher}}` vào email); nhập mã trên báo giá / hoá đơn (giảm trước thuế), giữ chỗ khi nháp, tính lượt khi chấp nhận / phát hành, trả lại khi từ chối / huỷ; thống kê lượt dùng và tổng đã giảm |
| Bản đồ quan hệ & bán thêm | Sơ đồ tổ chức người liên hệ, hội đồng mua hàng của cơ hội và điểm độ phủ; gợi ý bán thêm / bán chéo và khách quá chu kỳ mua lại |
| Báo cáo | Hơn 25 báo cáo chuẩn (biểu đồ cột / đường / tròn, drill-down), trình dựng báo cáo không cần SQL, gửi báo cáo định kỳ qua email, phân quyền báo cáo theo vùng dữ liệu |
| Tích hợp | REST API `/api/v1` bằng khóa API (quyền + vùng dữ liệu của người dùng gắn khóa, giới hạn 120 lượt/phút) và webhook 17 sự kiện ký HMAC, tự gửi lại khi lỗi |
| Bảo vệ dữ liệu cá nhân | Nhật ký đồng ý theo mục đích, yêu cầu của chủ thể dữ liệu (xuất / rút đồng ý / ẩn danh hoá), che SĐT / email theo vai trò, nhật ký truy xuất, chính sách lưu trữ |
| Kịch bản nghiệp vụ | Trang 17 luồng nghiệp vụ từng bước kèm tài khoản nên dùng và chứng từ mẫu đang ở đúng bước |
| Hướng dẫn sử dụng | Trang /Guide trong ứng dụng: chọn phân hệ để xem các nghiệp vụ, đánh dấu mức quan trọng (nội dung: `src/CRM.Web/Guide/GuideContent.cs`); sổ tay đầy đủ ở /Guide/Handbook: sổ tay theo nghiệp vụ và vai trò, có mục lục và tìm kiếm không dấu (nguồn: `src/CRM.Web/Guide/SO-TAY-HUONG-DAN.md`, nhúng vào ứng dụng) |

## 2. Cấu trúc (MVC)

```
CRM.sln
src/CRM.Web/
├── Controllers/       mỗi chức năng một controller (Leads, Customers, Opportunities, Quotes, Contracts, Invoices, Payments,
│   │                  PaymentPlans, DocTemplates, Journeys, Loyalty, Upsell, Privacy, Integrations, Reports, Scenarios...)
│   └── Api/           REST API /api/v1 (xác thực bằng khóa API, không dùng cookie)
├── Models/Entities/   thực thể EF Core theo nhóm file (Entities, Finance, Marketing, Support, Sla, Loyalty, Privacy,
│                      Integration, Engagement, PaymentPlan, DocumentTemplate, Reports...)
├── ViewModels/        dữ liệu riêng cho từng màn hình
├── Views/             Razor + Bootstrap 5; Views/Shared/Components = khối dùng lại (Tags, Consent, PaymentPlan, DocTemplateMenu...)
├── ViewComponents/    code của các khối dùng lại
├── Data/              CrmDbContext, SchemaUpgrader (nâng cấp DB cũ), DbSeeder + DemoData* (dữ liệu mẫu), ReportingSchema (view báo cáo)
├── Infrastructure/    nghiệp vụ và dịch vụ nền: Customer360, Loyalty, Journeys, Upsell, PaymentPlans, WordMerge, DocumentData,
│   │                  Integration (API + webhook), Privacy, Sla, Forecast, Email, Pdf, I18n, Permissions, BranchScope...
│   └── Reports/       báo cáo chuẩn, trình dựng, báo cáo động, gửi định kỳ, phân quyền báo cáo
├── wwwroot/           css, js, thư viện
└── appsettings.json
Dockerfile (có LibreOffice để xuất PDF từ mẫu Word), docker-compose.yml (PA A), docker-compose.shared-db.yml (PA B)
deploy-crm-shared-db.ps1 + run-crm-B.cmd   (tự triển khai PA B trên Windows)
docs/              HISTORY.md (lịch sử và quyết định thiết kế), SO-TAY-HUONG-DAN.md (hướng dẫn sử dụng)
```

Tác vụ nền (`BackgroundService`): email, webhook, hành trình, gửi báo cáo định kỳ, thông báo nhắc hạn, tự động hoá hằng giờ (quy tắc, gia hạn, lịch thanh toán, sức khoẻ khách hàng, điểm thưởng, chính sách lưu trữ).

## 3. Chạy trên máy (Visual Studio / dotnet)

1. Cài .NET SDK 10. Sửa `ConnectionStrings:CrmConnection` trong `src/CRM.Web/appsettings.json`.
2. `cd src/CRM.Web && dotnet run` (hoặc mở `CRM.sln`, F5).
3. Lần đầu ứng dụng tự tạo database `CRM_DB` và dữ liệu mẫu (4 người dùng, 10 khách hàng gồm 2 khách cá nhân, 10 lead, 12 cơ hội, 3 báo giá, ~24 hoạt động).

| Tài khoản | Mật khẩu | Vai trò |
|---|---|---|
| admin | Admin@123 | Quản trị hệ thống |
| manager | Manager@123 | Quản lý kinh doanh (trụ sở – thấy toàn chuỗi) |
| manager2 | Manager@123 | Quản lý chi nhánh Hà Nội (chỉ thấy dữ liệu chi nhánh HN) |
| sales1 | Sales@123 | Nhân viên kinh doanh |
| sales2 | Sales@123 | Nhân viên kinh doanh |
| support1 | Support@123 | Nhân viên chăm sóc khách hàng (phiếu hỗ trợ) |

## 4. Chạy bằng Docker

**Phương án B – dùng chung SQL Server đang chạy (giống HRM):** double-click `run-crm-B.cmd`. Script tự tìm container SQL Server, network, mật khẩu SA; tạo login riêng `crm_app` (chỉ quyền tạo database); chọn port trống từ 8100; ghi `.env`; build và chạy `crm-web`; mở trình duyệt. Log ghi ở `deploy.log`.

**Phương án A – SQL Server riêng:**
```bash
copy .env.example .env      # sửa port / mật khẩu nếu cần
docker compose up -d --build
```
Web: `http://localhost:8100`, SQL: `localhost,1435`.

Không trùng với HRM / Healthcare: project `crm`, container `crm-web` / `crm-sqlserver`, network `crm-net`, database `CRM_DB`, port 8100/1435.

**Đóng gói cài đặt cho máy khác (không kèm mã nguồn):**
```powershell
powershell -ExecutionPolicy Bypass -File .\deploy\build-package.ps1 -Version 1.0.0
```
Tạo `dist\crm-1.0.0.zip` (~560 MB) gồm image ứng dụng đã biên dịch + SQL Server + script `install.ps1` / `install.sh`, `backup.ps1`, `restore.ps1`, `uninstall.ps1` và `HUONG-DAN.txt`. Máy đích chỉ cần Docker, không cần Internet: giải nén → `install.ps1` (mặc định 5 khách hàng mẫu, tự sinh mật khẩu SQL). Thêm `-SkipSqlImage` để gói nhẹ (~100 MB) nếu máy đích có Internet. Mã nguồn các script gói nằm trong `deploy\package\`.

### Vận hành trên máy chủ (Phương án B)

- **Tự khởi động lại:** `crm-web` và CSDL dùng chung `healthtracker-db` đều có `restart: unless-stopped` (CSDL khai báo trong `docker-compose.yml` của HealthTracker). Docker Desktop tự chạy khi đăng nhập Windows.
- **Kiểm tra sức khoẻ:** `GET /health` trả `200 {"status":"ok"}` khi kết nối được CSDL, `503` khi không. Image có `HEALTHCHECK` gọi địa chỉ này mỗi 30 giây.
- **Báo ngừng hoạt động:** ứng dụng ghi nhịp mỗi 5 phút (`Infrastructure/Uptime.cs`); khi chạy lại sau hơn 15 phút ngừng (hoặc mất kết nối CSDL), quản trị hệ thống nhận thông báo trong app và email (nếu đã cấu hình SMTP).
- **Sao lưu và giám sát** (`deploy\ops\crm-ops.ps1`, cài bằng `deploy\ops\install-tasks.ps1`, gỡ bằng `-Remove`):
  - *CRM - Sao lưu hằng ngày* lúc 02:00 (máy tắt thì chạy bù): sao lưu `CRM_DB` có kiểm tra đọc lại, chép ra `D:\Backups\CRM`, giữ 14 ngày (chỉ xoá bản `CRM_DB_auto_*`, giữ bản sao lưu tay trước mỗi lần triển khai).
  - *CRM - Giám sát* mỗi 10 phút: container dừng thì bật lại, web unhealthy trong khi CSDL vẫn chạy thì khởi động lại web, cảnh báo khi bản sao lưu gần nhất quá 36 giờ.
  - Nhật ký: `D:\Backups\CRM\ops.log` (chỉ ghi khi trạng thái thay đổi).

## 5. Ghi chú kỹ thuật

- Database tạo bằng `EnsureCreated()` (DB mới) và nâng cấp bằng `Data/SchemaUpgrader.cs` (DB đã có): mỗi thay đổi cấu trúc thêm một bước SQL idempotent; kiểm tra bằng `tools/schema-check.sh` (xem `CLAUDE.md`).
- Tắt dữ liệu mẫu: `Database__SeedOnStartup=false`.
- Tiền tệ lưu `decimal(18,0)` (VNĐ). Xác suất mặc định = giá trị enum giai đoạn (10/25/50/75/100/0%).
- Mọi khóa ngoại `ON DELETE NO ACTION`; xóa khách hàng / cơ hội bị chặn khi đã có dữ liệu liên quan.

## 6. Hướng mở rộng

- Kết nối thật với dịch vụ ngoài: Zalo OA / ZNS và SMS brandname (hiện chiến dịch Zalo / SMS chỉ xuất danh sách), tổng đài (click-to-call, ghi âm), hoá đơn điện tử và phần mềm kế toán, ngân hàng (đối soát tự động để ghi phiếu thu).
- Ký số / ký điện tử báo giá và hợp đồng; luồng duyệt nhiều cấp dùng chung (hợp đồng, hạn mức tín dụng).
- Ứng dụng di động / PWA cho nhân viên thị trường (check-in GPS); trợ lý AI (tóm tắt khách hàng, soạn email).
- Kiểm thử: `dotnet test tests/CRM.Web.Tests` (unit test); `tools/schema-check.sh <file .bak>` so khớp schema DB nâng cấp với DB tạo mới. Quy tắc sửa code: `CLAUDE.md`.
- Mở rộng unit test cho `CustomerHealth`, `KpiService`, `PaymentPlanService`, `WordMerge`; kiểm thử tích hợp trên SQL Server.
