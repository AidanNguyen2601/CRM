# Sổ tay hướng dẫn sử dụng CRM

Dành cho người dùng và quản trị viên. Mỗi mục nêu: dùng để làm gì, vào đâu, làm thế nào, và lưu ý. Phần "Kịch bản nghiệp vụ" trong menu **Tổng quan → Kịch bản nghiệp vụ** có cùng nội dung dưới dạng luồng từng bước kèm chứng từ mẫu để bấm vào xem.

Mục lục: 1. Bắt đầu · 2. Bán hàng · 3. Hợp đồng – hoá đơn – thu tiền · 4. Lịch thanh toán tự động · 5. Chứng từ theo mẫu Word / PDF · 6. Chăm sóc & hỗ trợ · 7. Tiếp thị & hành trình tự động · 8. Khách hàng thân thiết · 9. Bản đồ quan hệ & bán thêm · 10. Báo cáo · 11. Tích hợp API & webhook · 12. Bảo vệ dữ liệu cá nhân · 13. Quản trị & vận hành · 14. Câu hỏi thường gặp

---

## 1. Bắt đầu

**Vai trò và phạm vi dữ liệu**

| Vai trò | Thấy gì | Làm được gì thêm |
|---|---|---|
| Nhân viên kinh doanh (Sales) | Chỉ dữ liệu mình phụ trách (hoặc được chia sẻ) | Lead, cơ hội, báo giá, hợp đồng, ghi phiếu thu |
| Nhân viên CSKH (Support) | Phiếu hỗ trợ, khảo sát NPS | Xử lý phiếu, gửi khảo sát |
| Quản lý | Toàn đơn vị mình và các đơn vị cấp dưới | Duyệt, phân công, báo cáo, cấu hình nghiệp vụ |
| Quản trị | Toàn hệ thống | Người dùng, phân quyền, tích hợp, bảo mật |

- Đổi ngôn ngữ Việt / Anh ở góc trên; ngôn ngữ chỉ đổi giao diện, số và ngày giữ định dạng Việt Nam.
- Quản trị bắt buộc bật xác thực 2 bước và đặt chính sách mật khẩu tại **Bảo mật & phân quyền**.
- Ma trận quyền chi tiết (xem / thêm / sửa / xóa / xuất / duyệt theo từng chức năng) cũng ở trang này; không có dòng nào nghĩa là được phép.

**Cấu hình lần đầu (quản trị làm một lần)**
1. **Công ty & chi nhánh**: khai báo pháp nhân, MST, địa chỉ, người đại diện, tài khoản ngân hàng, ký hiệu hoá đơn. Các thông tin này điền vào PDF và mẫu Word.
2. **Email → Cấu hình**: máy chủ SMTP và **địa chỉ website (SiteUrl)**. Thiếu SMTP thì email nằm trong hàng đợi; thiếu SiteUrl thì liên kết theo dõi mở/bấm và nút từ chối nhận tin trong email không hoạt động.
3. **Danh mục** (ngành, tỉnh/thành, nhóm sản phẩm, lý do thua...), **Người dùng**, **Sản phẩm & bảng giá**.
4. **Nhập dữ liệu Excel**: khách hàng, liên hệ, lead (ghép cột, chạy thử trước khi nhập).

---

## 2. Bán hàng

**Lead** (menu Bán hàng → Lead)
- Nguồn lead: nhập tay, Excel, **form website** (menu Tiếp thị → Form thu lead; tự lưu nguồn quảng cáo UTM và sự đồng ý xử lý dữ liệu) hoặc API.
- Điểm lead 0–100 tự tính; lọc điểm cao để gọi trước. Quản lý bật **tự phân bổ lead** tại Tự động hoá → Cấu hình tự phân bổ; lead mới chưa liên hệ sau N giờ sẽ báo quản lý.
- **Chuyển đổi** lead đủ điều kiện thành khách hàng + người liên hệ + cơ hội; hệ thống cảnh báo trùng và chuyển luôn lịch sử chăm sóc.
- Khi tạo khách hàng có thể **tra cứu theo mã số thuế**; hệ thống cảnh báo trùng MST / tên / email / điện thoại.

**Cơ hội & Pipeline**
- Kéo thả thẻ trên Pipeline hoặc đổi giai đoạn ở trang chi tiết. Thua phải ghi lý do. Thắng cơ hội tự nâng khách tiềm năng thành khách hàng.
- **Dự báo doanh số**: mỗi cơ hội thuộc nhóm Chắc chắn / Khả quan / Tiềm năng; hệ thống cảnh báo cơ hội thiếu việc tiếp theo hoặc lâu không tương tác.

**Báo giá**
- Giá tự lấy theo bảng giá của khách; chiết khấu thực tế so với giá chuẩn được tính tự động.
- **Chiết khấu vượt hạn mức** (mặc định 10%, chỉnh ở Bảng giá & chiết khấu) → báo giá chờ duyệt, chưa gửi được cho khách. Quản lý duyệt trong hạn mức của mình, vượt nữa cần quản trị.
- Gửi báo giá: email kèm PDF tự tạo, hoặc xuất theo mẫu Word riêng (mục 5). Khách chấp nhận → lập phương án kinh doanh / hợp đồng.

**Phương án kinh doanh**: doanh thu, giá vốn, chi phí, lợi nhuận; gửi trình quản lý duyệt, bị từ chối phải có ý kiến.

---

## 3. Hợp đồng – hoá đơn – thu tiền

- **Hợp đồng**: lập từ báo giá, phương án hoặc cơ hội. Có hàng hoá, **đợt thanh toán theo tỷ lệ %** (tổng phải 100%), điều khoản, chu kỳ thanh toán định kỳ, gói SLA hỗ trợ. Ký → chuyển **Đang thực hiện**, cơ hội chuyển Thắng.
- **Hoá đơn**: lập từ đợt thanh toán hoặc lẻ; **Phát hành** để có hiệu lực công nợ. Hoá đơn chỉ hủy được khi chưa có thanh toán. PDF "Đề nghị thanh toán" gửi khách (không thay thế hoá đơn điện tử).
- **Phiếu thu**: ghi thanh toán cho hoá đơn (thu một phần hoặc đủ); hệ thống tự cập nhật trạng thái hoá đơn. Phiếu thu không sửa; ghi sai thì quản lý xóa và lập lại. Mỗi phiếu thu cũng **tích điểm thưởng** cho khách (mục 8).
- **Công nợ**: báo cáo Tuổi nợ phải thu; hoá đơn quá hạn nhắc người phụ trách qua quy tắc tự động.
- **Gia hạn**: trước ngày hết hạn (mặc định 60 ngày) hệ thống tự tạo cơ hội gia hạn; nút **Gia hạn** tạo hợp đồng nháp nối tiếp. Menu Tài chính → Gia hạn & định kỳ liệt kê hợp đồng định kỳ, MRR/ARR.

---

## 4. Lịch thanh toán tự động (hợp đồng nhiều tháng)

**Dùng khi:** hợp đồng ký 12 tháng (hoặc nhiều quý) và mỗi kỳ cần tự động nhắc đề nghị thanh toán, xuất hoá đơn, xử lý phiếu thu.

**Tạo lịch** — trên trang hợp đồng, khối **Lịch thanh toán tự động** → **Tạo lịch**:

| Trường | Ý nghĩa |
|---|---|
| Số kỳ / Chu kỳ (tháng) | Gợi ý theo thời hạn hợp đồng; 12 tháng chu kỳ 1 → 12 kỳ |
| Ngày bắt đầu kỳ 1 | Mặc định ngày hiệu lực. Kỳ có ngày lập đã qua sẽ được lập ngay khi hợp đồng có hiệu lực |
| Lập hoá đơn trước đầu kỳ / Hạn thanh toán sau ngày lập | Ngày lập hoá đơn và hạn thu của từng kỳ |
| Hoá đơn | **Nháp** (nhân viên phát hành) hoặc **tự phát hành** |
| Phiếu thu | **Nhắc nhân viên ghi** khi đến hạn, hoặc **tự ghi khi đến hạn** (khách thu tự động / ủy nhiệm chi) |
| Gửi đề nghị thanh toán, nhắc trước hạn N ngày, báo quá hạn, gửi phiếu thu | Các email gửi khách |

Giá trị **trước thuế** của hợp đồng được chia đều các kỳ (kỳ cuối nhận phần lẻ); hoá đơn tính VAT của hợp đồng. Mỗi kỳ có thể sửa ngày và số tiền khi chưa lập hoá đơn, bỏ qua kỳ, hoặc **Chia lại số tiền** các kỳ chưa lập khi giá trị hợp đồng đổi.

**Hệ thống tự làm** (tác vụ nền chạy mỗi giờ; nút **Chạy ngay** để chạy tức thì):
1. Đến ngày lập: lập hoá đơn nháp hoặc phát hành; thông báo người phụ trách.
2. Hoá đơn phát hành: email **đề nghị thanh toán** kèm hoá đơn (mẫu Word mặc định loại *Hoá đơn* xuất PDF nếu có; không thì PDF dựng sẵn).
3. Trước hạn N ngày: nhắc khách và người phụ trách.
4. Đến hạn: tự ghi phiếu thu (ngày thu = hạn thanh toán) hoặc nhắc người phụ trách kèm liên kết ghi phiếu thu.
5. Quá hạn: nhắc người phụ trách và quản lý (lặp 7 ngày/lần), báo khách một lần.
6. Có phiếu thu (tự ghi hoặc nhân viên ghi): hoá đơn chuyển Đã thu và **email phiếu thu** gửi khách (đính kèm mẫu Word mặc định loại *Phiếu thu* nếu có).

**Theo dõi:** bảng kỳ ngay trong hợp đồng (trạng thái, hoá đơn, phiếu thu) và menu Tài chính → **Lịch thu tiền theo hợp đồng** (quá hạn, đến hạn 7 ngày, cần lập hoá đơn, đã thu tháng này; lọc theo người phụ trách).

**Lưu ý**
- Lịch chỉ chạy khi hợp đồng **Đang thực hiện**. Tạm dừng / chạy lại được; chỉ xóa lịch khi chưa có hoá đơn.
- Khách chuyển khoản thông thường: chọn "Nhắc nhân viên ghi phiếu thu" (hệ thống chưa kết nối ngân hàng nên không biết tiền đã về).
- Khách chưa có email: chỉ báo người phụ trách. Cần SMTP đã cấu hình.
- Hợp đồng đã có lịch thì cách lập hoá đơn định kỳ cũ (chu kỳ + số tiền mỗi kỳ trên hợp đồng) bỏ qua, không lập trùng.
- Gia hạn hợp đồng chưa tự sao chép lịch; tạo lịch mới cho hợp đồng nối tiếp.

---

## 5. Chứng từ theo mẫu Word / PDF

**Chuẩn bị mẫu** (quản lý / quản trị): menu Quản trị → **Mẫu chứng từ Word**.
1. Chọn loại chứng từ (báo giá, hợp đồng, hoá đơn, phiếu thu, thư khách hàng, thư chào hàng cơ hội, phiếu hỗ trợ).
2. Bấm **Tải file mẫu ví dụ**, chỉnh trong Word (logo, bố cục, điều khoản) rồi **Tải lên mẫu**; hoặc **Dùng ngay mẫu ví dụ**. Có thể đặt một mẫu là **mặc định**.
3. Trong Word gõ biến dạng `{{KhachHang}}`, `{{TongTien}}`, `{{TongTienBangChu}}`... Danh sách biến đầy đủ nằm bên phải trang mẫu của từng loại. Gõ liền cả cụm `{{...}}`; Word có tách thành nhiều đoạn định dạng cũng vẫn trộn đúng.
4. **Dòng bảng lặp:** đặt `{{Dong.TenHang}}`, `{{Dong.SoLuong}}`, `{{Dong.DonGia}}`, `{{Dong.ThanhTien}}`... trong **một dòng** của bảng – hệ thống nhân dòng đó theo từng sản phẩm. Hợp đồng có thêm `{{Moc.TenDot}}`, `{{Moc.SoTien}}`... cho đợt thanh toán.
5. Biến để trống nếu không có dữ liệu; biến gõ sai tên được giữ nguyên (và cảnh báo khi tải lên) để dễ phát hiện. Chỉ nhận `.docx`.

**Xuất chứng từ:** trên trang báo giá / hợp đồng / hoá đơn / phiếu thu / khách hàng / cơ hội / phiếu hỗ trợ bấm **In theo mẫu** → chọn mẫu:
- **Word** hoặc **PDF** để tải về;
- **Lưu** vào mục tài liệu của bản ghi;
- **Gửi email**: mở màn soạn email có file đính kèm sẵn.

**Trộn hàng loạt:** ở trang mẫu bấm **Trộn hàng loạt**, chọn tối đa 100 bản ghi → tải về một tệp ZIP gồm các file Word hoặc PDF (vd. thư thông báo gia hạn cho nhiều khách).

**Lưu ý:** thông tin bên bán lấy từ **Công ty & chi nhánh** (khai báo đủ thì chứng từ mới điền đủ). PDF cần LibreOffice trên máy chủ (đã có trong image Docker; chạy `dotnet run` trên máy tự cài thì cài thêm LibreOffice, nếu không chỉ xuất được Word). Mọi lần xuất ghi vào nhật ký truy xuất.

---

## 6. Chăm sóc & hỗ trợ

- **Phiếu hỗ trợ**: nhận qua điện thoại, email (hộp thư → phiếu), cổng khách hàng. **SLA & giờ làm việc** (menu Hỗ trợ): chính sách theo độ ưu tiên, tính theo giờ làm việc, dừng đồng hồ khi chờ khách, báo quản lý khi trễ hạn; gán chính sách riêng cho khách VIP hoặc hợp đồng.
- **Kho kiến thức**: bài hướng dẫn nội bộ và cho khách xem trên cổng.
- **Cổng khách hàng**: mời người liên hệ (trên form người liên hệ) để họ gửi / theo dõi yêu cầu, xem hoá đơn và hợp đồng.
- **Khảo sát NPS**: tạo đợt, gửi email thang điểm 0–10 bấm được ngay, khách chấm ≤ 6 báo người phụ trách; kết quả ra điểm NPS.
- **Sức khoẻ khách hàng**: điểm 0–100 gộp tương tác, hỗ trợ, công nợ, NPS, hợp đồng; khách xuống mức rủi ro được báo người phụ trách.
- **Khách hàng 360°**: trang chi tiết khách hàng gom toàn bộ dữ liệu, mục "Cần chú ý" và dòng thời gian.

---

## 7. Tiếp thị & hành trình tự động

**Chiến dịch**: lập danh sách đối tượng từ phân khúc khách hàng / lead, gửi email hàng loạt có biến cá nhân hoá và liên kết từ chối nhận tin, đo phản hồi, chi phí/lead, ROI. Người đã rút đồng ý email tiếp thị tự bị bỏ qua.

**Hành trình tự động** (menu Tiếp thị → Hành trình tự động; quản lý / quản trị)
1. **Thêm hành trình** → chọn mẫu dựng sẵn (nuôi dưỡng lead, chào mừng khách mới, nhắc gia hạn, kéo khách quay lại) hoặc trống.
2. **Điều kiện vào:** phân khúc tự cập nhật (loại khách, ngành, tỉnh, hạng thành viên, nhãn, người phụ trách...), có lead mới, khách mới (ký hợp đồng đầu tiên), sinh nhật người liên hệ, hợp đồng sắp hết hạn, khách lâu không mua, điểm thưởng sắp hết hạn.
3. **Các bước:** gửi email, chờ (ngày/giờ), điều kiện (đã mở / đã bấm email gần nhất, có hoạt động, có cơ hội mở, là khách hàng, hạng ≥ mức chỉ định; sai thì nhảy bước hoặc kết thúc), giao việc cho người phụ trách, báo người phụ trách, gắn nhãn. Biến trộn: `{{Ten}}`, `{{KhachHang}}`, `{{NhanVien}}`, `{{DiemThuong}}`, `{{HangThanhVien}}`...
4. Mở trang chi tiết → **Gửi thử cho tôi** từng email → **Bắt đầu chạy**. Mỗi 5 phút hệ thống đưa đối tượng mới vào và chạy bước đến hạn.
5. Theo dõi: số người đang chạy / hoàn thành / thoát, tỷ lệ mở và bấm theo từng bước. Lead chuyển đổi, khách thắng cơ hội, người từ chối nhận tin tự thoát hành trình. Tạm dừng thì đối tượng giữ nguyên bước.

Cần SiteUrl trong cấu hình email để đếm mở / bấm và để nút từ chối nhận tin hoạt động.

---

## 8. Khách hàng thân thiết

Menu Khách hàng → **Khách hàng thân thiết**.
- **Tích điểm tự động** khi ghi phiếu thu: mặc định 10 triệu đồng = 1 điểm, nhân hệ số của hạng hiện tại, làm tròn xuống. Xóa phiếu thu thì thu hồi điểm.
- **Hạng** (mặc định Thành viên – Bạc – Vàng – Kim cương) xét theo tổng điểm tích lũy; lên hạng thì báo người phụ trách. Hạng chỉ giảm khi điểm bị thu hồi / trừ, không giảm khi điểm hết hạn hay đã đổi.
- **Hết hạn điểm** (mặc định 12 tháng); điểm cũ nhất được dùng trước.
- Trang từng khách: sổ điểm, quyền lợi hạng, **Đổi điểm** (mặc định 1 điểm = 100.000 đ, tối thiểu 10 điểm), **Điều chỉnh điểm** kèm lý do (quản lý).
- **Cấu hình chương trình** (quản lý): quy tắc tích / đổi / hết hạn và bảng hạng; lưu cấu hình sẽ xếp lại hạng mọi khách. Nút **Tích điểm từ lịch sử thanh toán** tính bù cho phiếu thu cũ (chạy một lần khi bắt đầu).
- Điểm chỉ tính cho khách loại Khách hàng / Đối tác. Báo cáo "Khách hàng thân thiết theo hạng".

---

## 9. Bản đồ quan hệ & bán thêm

**Bản đồ quan hệ (B2B)**
- Trên **Người liên hệ** đặt: báo cáo cho ai (cùng khách hàng, hệ thống chặn vòng), vai trò mua hàng, thái độ, độ thân thiết 1–5. Trang khách hàng có tab **Sơ đồ quan hệ** vẽ sơ đồ tổ chức, màu viền theo thái độ.
- Trên **cơ hội**, khối **Hội đồng mua hàng**: thêm người tham gia quyết định kèm vai trò, thái độ, mức ảnh hưởng; hệ thống chấm **độ phủ quan hệ** và cảnh báo (chưa gặp người quyết định, người quyết định phản đối / yếu quan hệ, thiếu người ủng hộ nội bộ, chỉ một đầu mối).

**Gợi ý bán thêm** (menu Bán hàng → Gợi ý bán thêm)
- Dựa trên dòng hàng của hợp đồng đã ký và hoá đơn đã phát hành (cần ít nhất 3 khách đã mua): sản phẩm **thường mua cùng** (lift > 1,1, tối thiểu 2 khách) và **mức phổ biến trong ngành**. Mỗi gợi ý có điểm 0–100, lý do, giá trị ước tính.
- **Tạo cơ hội** một nút (giai đoạn Đánh giá, gán người phụ trách khách) hoặc **Bỏ qua**; gợi ý đã xử lý ẩn 180 ngày. Số liệu làm mới 15 phút một lần.
- Tab **Khách quá chu kỳ mua lại**: khách có ≥ 3 lần mua, đã quá 1,5 lần khoảng cách trung bình và hơn 60 ngày.
- Trang khách hàng có thẻ 3 gợi ý hàng đầu.

---

## 10. Báo cáo

- Menu **Báo cáo**: hơn 25 báo cáo chuẩn theo nhóm (bán hàng, khách hàng & tiếp thị, tài chính, hỗ trợ), có biểu đồ cột / đường / tròn, bấm tên / mã để mở chi tiết, xuất Excel.
- **Dựng báo cáo không cần SQL**: Tạo báo cáo mới → nguồn **Trình dựng** → chọn bộ dữ liệu, cột, nhóm (ngày/tháng/quý/năm), phép tính (đếm, cộng, trung bình, nhỏ nhất, lớn nhất), điều kiện lọc (tick **Hỏi khi chạy** để người xem tự nhập), sắp xếp, top N, biểu đồ. Người rành kỹ thuật có thể viết SQL chỉ đọc.
- **Gửi báo cáo định kỳ**: nút Lên lịch gửi trên báo cáo, hoặc menu Gửi báo cáo định kỳ. Hằng ngày / tuần / tháng, kỳ dữ liệu tính lùi từ ngày gửi; mỗi người nhận số liệu **trong đúng vùng dữ liệu của mình**, kèm Excel. Hệ thống kiểm tra lịch mỗi 5 phút.
- **Phân quyền báo cáo** (quản trị): cho phép / chặn từng báo cáo theo vai trò hoặc người dùng, giới hạn vùng dữ liệu (của mình / đơn vị / đơn vị chỉ định / toàn hệ thống) và quyền xuất Excel.

---

## 11. Tích hợp API & webhook (quản trị)

Menu Quản trị → **Tích hợp: API & webhook**; tài liệu đầy đủ ở **Tài liệu API**.
1. Tạo một **người dùng riêng** cho hệ thống kết nối và cấp quyền tối thiểu.
2. **Tạo khóa API** chọn người dùng đó: khóa `crm_...` chỉ hiện một lần (lưu băm SHA-256); có thể chỉ đọc, đặt hạn, **thu hồi**. Khóa chạy đúng quyền chức năng và vùng dữ liệu của người dùng gắn với khóa.
3. Gọi API: header `Authorization: Bearer crm_...`, đường dẫn gốc `/api/v1`. Có khách hàng, liên hệ, lead, cơ hội, phiếu hỗ trợ (đọc / thêm / sửa) và hợp đồng, hoá đơn, phiếu thu, sản phẩm (đọc). Giới hạn 120 lượt / phút / khóa (vượt: HTTP 429).
4. **Webhook**: Thêm webhook → nhập URL (http/https), chọn sự kiện (lead mới, cơ hội thắng / thua / chuyển giai đoạn, hợp đồng ký, hoá đơn phát hành / đã thu, phiếu thu, phiếu hỗ trợ...). Mỗi lần gửi có `X-CRM-Signature = sha256=HMAC(khóa ký, timestamp + "." + nội dung)`; hệ thống nhận nên kiểm chữ ký và bỏ yêu cầu cũ hơn 5 phút. Lỗi thì gửi lại sau 1, 5, 30 phút, 2 và 6 giờ; lỗi liên tiếp 30 lần thì tự tắt và báo quản trị. Có **Gửi thử**, **Gửi lại**, lịch sử 50 lần gần nhất.

---

## 12. Bảo vệ dữ liệu cá nhân

Menu Quản trị → **Bảo vệ dữ liệu cá nhân** (quản lý / quản trị); cấu hình do quản trị.
- **Đồng ý theo 5 mục đích** (xử lý dữ liệu, email / SMS-Zalo / cuộc gọi tiếp thị, chia sẻ bên thứ ba). Tự ghi từ form website, API, nút từ chối nhận tin; nhân viên ghi tay (kèm căn cứ) ở khối "Đồng ý xử lý dữ liệu cá nhân" trên trang khách hàng, liên hệ, lead. Bản ghi không sửa / xóa (làm bằng chứng).
- **Yêu cầu của chủ thể dữ liệu**: **Tiếp nhận yêu cầu** → gắn với khách hàng / liên hệ / lead → **Tải bản sao dữ liệu (JSON)**, **Rút toàn bộ đồng ý tiếp thị**, hoặc **Ẩn danh hoá** (xóa tên, email, điện thoại, ngày sinh, ghi chú, trường tùy biến và bản sao trong danh sách chiến dịch, email đã gửi, lịch sử thay đổi; giữ hợp đồng, hoá đơn, phiếu thu theo quy định kế toán; không hoàn tác). Hạn xử lý mặc định 3 ngày, hệ thống nhắc khi sắp / đã quá hạn.
- **Che SĐT / email**: bật ở Cấu hình, chọn vai trò được xem đầy đủ; người khác bấm **Hiện** (mỗi lần có ghi nhật ký).
- **Chỉ gửi tiếp thị cho người đã đồng ý rõ ràng**: tùy chọn; mặc định gửi cho mọi người trừ người đã từ chối.
- **Chính sách lưu trữ**: tự ẩn danh hoá lead không chuyển đổi, không hoạt động sau N tháng (mặc định tắt).
- **Nhật ký truy xuất**: mọi lần xuất Excel / CSV / Word / PDF, xem thông tin bị che, xuất dữ liệu chủ thể, ẩn danh hoá.

---

## 13. Quản trị & vận hành

**Dữ liệu mẫu** (Quản trị → Dữ liệu mẫu): nạp thêm khách hàng kèm chuỗi nghiệp vụ, phiếu hỗ trợ, chiến dịch, và **nạp dữ liệu mẫu mở rộng** (bảng giá, nhãn, khảo sát, form web, điểm thưởng, quan hệ liên hệ, hành trình mẫu...). Chỉ để dùng thử, luôn là nạp thêm.

**Tác vụ nền** (tự chạy, không cần thao tác):

| Tác vụ | Tần suất | Việc làm |
|---|---|---|
| Thông báo nhắc hạn | 10 phút | Việc / phiếu sắp đến hạn hoặc trễ SLA |
| Email | định kỳ | Gửi hàng đợi email (thử lại tối đa 3 lần) |
| Webhook | 10 giây | Gửi sự kiện, thử lại theo lịch lùi dần |
| Hành trình | 5 phút | Đưa đối tượng vào và chạy bước |
| Gửi báo cáo định kỳ | 5 phút | Gửi báo cáo đến lịch |
| Tự động hoá | 1 giờ | Quy tắc theo thời gian, chấm điểm lead, gia hạn, hoá đơn định kỳ, **lịch thanh toán**, sức khoẻ khách hàng, điểm thưởng hết hạn, chính sách lưu trữ, nhắc yêu cầu dữ liệu cá nhân |

**Triển khai (Docker)**: chạy `run-crm-B.cmd` (hoặc `docker compose -f docker-compose.shared-db.yml up -d --build`) để build lại và khởi động `crm-web` cổng 8100. Cơ sở dữ liệu `CRM_DB` nằm trong container SQL Server dùng chung `healthtracker-db` — **container này phải chạy thì CRM mới lên**. Image có LibreOffice (~840 MB) để xuất PDF từ mẫu Word.

**Sao lưu / khôi phục**: sao lưu `CRM_DB` bằng `BACKUP DATABASE` (file `.bak` trong `/var/opt/mssql/backup` của container SQL) **trước mỗi lần nâng cấp**; khôi phục bằng `RESTORE DATABASE ... WITH REPLACE`. Nâng cấp cấu trúc dữ liệu chạy tự động khi `crm-web` khởi động (`SchemaUpgrader`), chạy lại nhiều lần vẫn an toàn.

---

## 14. Câu hỏi thường gặp

- **Không thấy menu / nút nào đó?** Do vai trò hoặc ma trận quyền (Bảo mật & phân quyền); hoặc bản ghi không thuộc vùng dữ liệu của bạn.
- **Email không gửi đi?** Kiểm tra Email → Cấu hình (SMTP) và trang Email đã gửi để xem trạng thái / lỗi.
- **Liên kết từ chối nhận tin hoặc đếm lượt mở không hoạt động?** Chưa khai báo SiteUrl trong cấu hình email.
- **Nút PDF không hiện ở "In theo mẫu"?** Máy chủ chưa có LibreOffice; chỉ xuất được Word.
- **Chứng từ Word thiếu thông tin bên bán?** Khai báo MST, địa chỉ, người đại diện, tài khoản ở Công ty & chi nhánh.
- **Lịch thanh toán không chạy?** Hợp đồng phải Đang thực hiện, lịch không tạm dừng; thử **Chạy ngay**. Kiểm tra khách có email.
- **Gợi ý bán thêm trống?** Cần dữ liệu mua (hợp đồng đã ký hoặc hoá đơn đã phát hành có gắn sản phẩm) của ít nhất 3 khách.
- **Điểm thưởng đều bằng 0?** Bấm **Tích điểm từ lịch sử thanh toán** một lần ở trang Khách hàng thân thiết.
- **Ghi nhầm phiếu thu / phát hành nhầm hoá đơn?** Phiếu thu: quản lý xóa và lập lại. Hoá đơn: hủy được khi chưa có thanh toán.
