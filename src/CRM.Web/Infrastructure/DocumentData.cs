using System.Globalization;
using System.Security.Claims;
using CRM.Web.Data;
using CRM.Web.Models.Entities;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace CRM.Web.Infrastructure;

/// <summary>Một loại chứng từ dùng mẫu Word: tên, file đính kèm, các biến dùng được</summary>
public record DocTypeDef(string Key, string Label, AttachmentTarget Target, string Icon, (string Name, string Desc)[] Fields, (string List, (string Name, string Desc)[] Cols)[] Lists);

/// <summary>Danh mục loại chứng từ và biến trộn (hiển thị trên trang mẫu, dùng kiểm tra mẫu khi tải lên)</summary>
public static class DocTypes
{
    public static readonly (string Name, string Desc)[] Common =
    {
        ("CongTy", "Tên công ty / pháp nhân bán"), ("MSTCongTy", "Mã số thuế bên bán"), ("DiaChiCongTy", "Địa chỉ bên bán"), ("DienThoaiCongTy", "Điện thoại bên bán"),
        ("EmailCongTy", "Email bên bán"), ("DaiDienCongTy", "Người đại diện bên bán"), ("TaiKhoanCongTy", "Tài khoản ngân hàng bên bán"),
        ("NgayHomNay", "Ngày hôm nay (dd/MM/yyyy)"), ("Ngay", "Ngày (hôm nay)"), ("Thang", "Tháng (hôm nay)"), ("Nam", "Năm (hôm nay)"),
        ("NhanVien", "Người phụ trách"), ("EmailNhanVien", "Email người phụ trách")
    };

    public static readonly (string Name, string Desc)[] CustomerFields =
    {
        ("KhachHang", "Tên khách hàng"), ("MaKH", "Mã khách hàng"), ("MaSoThue", "Mã số thuế khách hàng"), ("DiaChi", "Địa chỉ khách hàng"), ("ThanhPho", "Tỉnh / thành"),
        ("DienThoai", "Điện thoại khách hàng"), ("Email", "Email khách hàng"), ("NganhNghe", "Ngành nghề"),
        ("LoaiHinh", "Doanh nghiệp / Cá nhân"), ("GioiTinh", "Giới tính (khách cá nhân)"), ("NgaySinh", "Ngày sinh (khách cá nhân)"), ("SoCCCD", "Số CCCD / hộ chiếu (khách cá nhân)"),
        ("DinhDanh", "\"Mã số thuế: …\" (doanh nghiệp) hoặc \"CCCD: …\" (cá nhân)"),
        ("NguoiLienHe", "Người liên hệ"), ("ChucVuLienHe", "Chức vụ người liên hệ"), ("DienThoaiLienHe", "Điện thoại người liên hệ"), ("EmailLienHe", "Email người liên hệ"),
        ("HangThanhVien", "Hạng thành viên"), ("DiemThuong", "Điểm thưởng hiện có")
    };

    private static readonly (string, string)[] LineCols =
    {
        ("STT", "Số thứ tự"), ("MaHang", "Mã hàng"), ("TenHang", "Tên hàng hoá / dịch vụ"), ("DonViTinh", "Đơn vị tính"), ("SoLuong", "Số lượng"),
        ("DonGia", "Đơn giá"), ("ChietKhau", "Chiết khấu (%) – báo giá"), ("ThanhTien", "Thành tiền")
    };

    private static readonly (string, string)[] MilestoneCols =
    {
        ("STT", "Số thứ tự"), ("TenDot", "Tên đợt thanh toán"), ("TyLe", "Tỷ lệ (%)"), ("SoTien", "Số tiền"), ("NgayDuKien", "Ngày dự kiến"), ("DieuKien", "Điều kiện")
    };

    public static readonly DocTypeDef[] All =
    {
        new("Quote", "Báo giá", AttachmentTarget.Quote, "quote", new[]
        {
            ("SoChungTu", "Số báo giá"), ("NgayChungTu", "Ngày báo giá"), ("HieuLucDen", "Hiệu lực đến"), ("TrangThai", "Trạng thái"),
            ("CongTienHang", "Cộng tiền hàng"), ("TyLeChietKhau", "Chiết khấu chung (%)"), ("ChietKhau", "Tiền chiết khấu"), ("MaVoucher", "Mã voucher"), ("GiamVoucher", "Tiền giảm theo voucher"), ("ThueSuat", "Thuế suất GTGT (%)"),
            ("TienThue", "Tiền thuế GTGT"), ("TongTien", "Tổng thanh toán"), ("TongTienBangChu", "Tổng thanh toán bằng chữ"), ("DieuKhoan", "Điều khoản báo giá")
        }, new[] { ("Dong", LineCols) }),
        new("Contract", "Hợp đồng", AttachmentTarget.Contract, "contract", new[]
        {
            ("SoChungTu", "Số hợp đồng"), ("TieuDe", "Tiêu đề hợp đồng"), ("NgayKy", "Ngày ký"), ("NgayBatDau", "Ngày hiệu lực"), ("NgayKetThuc", "Ngày kết thúc"),
            ("TrangThai", "Trạng thái"), ("CongTienHang", "Giá trị trước thuế"), ("ThueSuat", "Thuế suất GTGT (%)"), ("TienThue", "Tiền thuế GTGT"),
            ("TongTien", "Tổng giá trị"), ("TongTienBangChu", "Tổng giá trị bằng chữ"), ("DieuKhoanThanhToan", "Điều khoản thanh toán"),
            ("DieuKhoanChung", "Điều khoản chung (cấu hình Mẫu in PDF)"), ("ChuKyThanhToan", "Chu kỳ thanh toán định kỳ"), ("GhiChu", "Ghi chú")
        }, new[] { ("Dong", LineCols), ("Moc", MilestoneCols) }),
        new("Invoice", "Hoá đơn / đề nghị thanh toán", AttachmentTarget.Invoice, "invoice", new[]
        {
            ("SoChungTu", "Ký hiệu – số hoá đơn"), ("KyHieu", "Ký hiệu"), ("SoHoaDon", "Số hoá đơn"), ("NgayChungTu", "Ngày hoá đơn"), ("HanThanhToan", "Hạn thanh toán"),
            ("SoHopDong", "Số hợp đồng"), ("TrangThai", "Trạng thái"), ("CongTienHang", "Cộng tiền hàng"), ("MaVoucher", "Mã voucher"), ("GiamVoucher", "Tiền giảm theo voucher"), ("ThueSuat", "Thuế suất GTGT (%)"), ("TienThue", "Tiền thuế GTGT"),
            ("TongTien", "Tổng thanh toán"), ("TongTienBangChu", "Tổng thanh toán bằng chữ"), ("DaThu", "Đã thu"), ("ConPhaiThu", "Còn phải thu"),
            ("ConPhaiThuBangChu", "Còn phải thu bằng chữ"), ("GhiChu", "Ghi chú")
        }, new[] { ("Dong", LineCols) }),
        new("Payment", "Phiếu thu", AttachmentTarget.Payment, "wallet", new[]
        {
            ("SoChungTu", "Số phiếu thu"), ("NgayChungTu", "Ngày thu"), ("SoTien", "Số tiền"), ("SoTienBangChu", "Số tiền bằng chữ"), ("PhuongThuc", "Phương thức"),
            ("ThamChieu", "Số chứng từ / UNC"), ("NoiDung", "Nội dung"), ("SoHoaDon", "Hoá đơn"), ("SoHopDong", "Hợp đồng")
        }, Array.Empty<(string, (string, string)[])>()),
        new("Customer", "Thư / văn bản gửi khách hàng", AttachmentTarget.Customer, "customer", new[]
        {
            ("DoanhThu12Thang", "Doanh thu 12 tháng gần nhất"), ("CongNo", "Công nợ còn phải thu"), ("SoHopDongHieuLuc", "Số hợp đồng đang thực hiện")
        }, Array.Empty<(string, (string, string)[])>()),
        new("Opportunity", "Thư chào hàng / đề xuất (cơ hội)", AttachmentTarget.Opportunity, "opportunity", new[]
        {
            ("TenCoHoi", "Tên cơ hội"), ("GiaiDoan", "Giai đoạn"), ("GiaTri", "Giá trị dự kiến"), ("GiaTriBangChu", "Giá trị bằng chữ"), ("NgayDuKienChot", "Ngày dự kiến chốt"), ("MoTa", "Mô tả")
        }, Array.Empty<(string, (string, string)[])>()),
        new("Ticket", "Biên bản / phiếu hỗ trợ", AttachmentTarget.Ticket, "support", new[]
        {
            ("SoChungTu", "Số phiếu"), ("TieuDe", "Tiêu đề"), ("MoTa", "Mô tả yêu cầu"), ("MucDoUuTien", "Độ ưu tiên"), ("TrangThai", "Trạng thái"),
            ("NgayTiepNhan", "Ngày tiếp nhận"), ("HanGiaiQuyet", "Hạn giải quyết"), ("NguoiXuLy", "Người xử lý"), ("SanPham", "Sản phẩm / dịch vụ")
        }, Array.Empty<(string, (string, string)[])>())
    };

    public static DocTypeDef? Get(string? key) => All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Mọi tên biến hợp lệ của loại chứng từ (kể cả cột danh sách "Dong.TenHang")</summary>
    public static HashSet<string> Known(DocTypeDef t) =>
        Common.Concat(CustomerFields).Concat(t.Fields).Select(f => f.Name)
            .Concat(t.Lists.SelectMany(l => l.Cols.Select(c => l.List + "." + c.Name))).ToHashSet(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Dựng dữ liệu trộn cho một bản ghi (kiểm tra vùng dữ liệu người dùng được xem)</summary>
public class DocumentDataService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private readonly CrmDbContext _db;
    private readonly BranchScope _scope;
    private readonly SettingsStore _settings;
    public DocumentDataService(CrmDbContext db, BranchScope scope, SettingsStore settings) { _db = db; _scope = scope; _settings = settings; }

    private static string Money(decimal v) => v.ToString("N0", Vi);
    private static string Num(decimal v) => v.ToString("0.##", Vi);
    private static string? D(DateTime? d) => d?.ToString("dd/MM/yyyy");

    private async Task CommonAsync(MergeData m, int branchId, int? ownerId)
    {
        var legal = _scope.Snapshot.LegalEntityOf(branchId);
        var today = DateTime.Today;
        m.Fields["CongTy"] = legal?.Name; m.Fields["MSTCongTy"] = legal?.TaxCode; m.Fields["DiaChiCongTy"] = legal?.Address; m.Fields["DienThoaiCongTy"] = legal?.Phone;
        m.Fields["EmailCongTy"] = legal?.Email; m.Fields["DaiDienCongTy"] = legal?.Representative; m.Fields["TaiKhoanCongTy"] = legal?.BankAccount;
        m.Fields["NgayHomNay"] = today.ToString("dd/MM/yyyy"); m.Fields["Ngay"] = today.Day.ToString("00"); m.Fields["Thang"] = today.Month.ToString("00"); m.Fields["Nam"] = today.Year.ToString();
        var owner = ownerId.HasValue ? await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => new { u.FullName, u.Email }).FirstOrDefaultAsync() : null;
        m.Fields["NhanVien"] = owner?.FullName; m.Fields["EmailNhanVien"] = owner?.Email;
    }

    private async Task CustomerAsync(MergeData m, int? customerId, int? contactId)
    {
        if (customerId == null) return;
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return;
        m.Fields["KhachHang"] = c.Name; m.Fields["MaKH"] = c.Code; m.Fields["MaSoThue"] = c.TaxCode; m.Fields["DiaChi"] = c.Address; m.Fields["ThanhPho"] = c.City;
        m.Fields["DienThoai"] = c.Phone; m.Fields["Email"] = c.Email; m.Fields["NganhNghe"] = c.Industry;
        m.Fields["LoaiHinh"] = c.Kind.GetDisplayName(); m.Fields["GioiTinh"] = c.Gender?.GetDisplayName(); m.Fields["NgaySinh"] = c.BirthDate?.ToString("dd/MM/yyyy"); m.Fields["SoCCCD"] = c.IdNumber;
        m.Fields["DinhDanh"] = c.IsIndividual ? (string.IsNullOrEmpty(c.IdNumber) ? null : "CCCD: " + c.IdNumber) : (string.IsNullOrEmpty(c.TaxCode) ? null : "Mã số thuế: " + c.TaxCode);
        var ct = contactId.HasValue
            ? await _db.Contacts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == contactId)
            : await _db.Contacts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CustomerId == customerId && x.AnonymizedAt == null).OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id).FirstOrDefaultAsync();
        m.Fields["NguoiLienHe"] = ct?.FullName; m.Fields["ChucVuLienHe"] = ct?.JobTitle; m.Fields["DienThoaiLienHe"] = ct?.Phone; m.Fields["EmailLienHe"] = ct?.Email;
        var loyalty = await _settings.GetAsync<LoyaltySettings>(LoyaltySettings.Key);
        m.Fields["HangThanhVien"] = loyalty.TierById(c.LoyaltyTierId)?.Label; m.Fields["DiemThuong"] = c.LoyaltyPoints.ToString("N0", Vi);
    }

    private record LineRow(int Sort, string? Code, string Desc, string? Unit, decimal Qty, decimal Price, decimal? Discount, decimal Total);

    private static List<Dictionary<string, string?>> Lines(IEnumerable<LineRow> lines)
    {
        var i = 0;
        return lines.OrderBy(l => l.Sort).Select(l => new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["STT"] = (++i).ToString(), ["MaHang"] = l.Code, ["TenHang"] = l.Desc, ["DonViTinh"] = l.Unit, ["SoLuong"] = Num(l.Qty),
            ["DonGia"] = Money(l.Price), ["ChietKhau"] = l.Discount is > 0 ? Num(l.Discount.Value) : "", ["ThanhTien"] = Money(l.Total)
        }).ToList();
    }

    private static LineRow Row(SalesLineBase l) => new(l.SortOrder, l.Product?.Code, l.Description, l.Unit, l.Quantity, l.UnitPrice, null, l.LineTotal);

    /// <summary>Dữ liệu trộn; null = không có bản ghi hoặc ngoài vùng dữ liệu người dùng</summary>
    public async Task<MergeData?> BuildAsync(string type, int id, ClaimsPrincipal user)
    {
        var m = new MergeData();
        switch (type)
        {
            case "Quote":
            {
                var q = await _db.Quotes.VisibleTo(user, _db).AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Product).FirstOrDefaultAsync(x => x.Id == id);
                if (q == null) return null;
                await CommonAsync(m, q.BranchId, q.OwnerId); await CustomerAsync(m, q.CustomerId, q.ContactId);
                m.Fields["SoChungTu"] = q.Number; m.Fields["NgayChungTu"] = D(q.QuoteDate); m.Fields["HieuLucDen"] = D(q.ValidUntil); m.Fields["TrangThai"] = q.Status.GetDisplayName();
                m.Fields["CongTienHang"] = Money(q.SubTotal); m.Fields["TyLeChietKhau"] = Num(q.DiscountPercent); m.Fields["ChietKhau"] = Money(q.DiscountAmount); m.Fields["MaVoucher"] = q.VoucherCode; m.Fields["GiamVoucher"] = q.VoucherDiscount > 0 ? Money(q.VoucherDiscount) : null;
                m.Fields["ThueSuat"] = Num(q.VatPercent); m.Fields["TienThue"] = Money(q.VatAmount); m.Fields["TongTien"] = Money(q.Total); m.Fields["TongTienBangChu"] = MoneyWords.Vietnamese(q.Total);
                m.Fields["DieuKhoan"] = q.Terms;
                m.Lists["Dong"] = Lines(q.Lines.Select(l => new LineRow(l.SortOrder, l.Product?.Code, l.Description, l.Unit, l.Quantity, l.UnitPrice, l.DiscountPercent, l.LineTotal)));
                m.Title = I18n.T("Báo giá {0}", q.Number); m.FileBase = "BaoGia_" + q.Number;
                break;
            }
            case "Contract":
            {
                var c = await _db.Contracts.VisibleTo(user, _db).AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Product).Include(x => x.Milestones).FirstOrDefaultAsync(x => x.Id == id);
                if (c == null) return null;
                await CommonAsync(m, c.BranchId, c.OwnerId); await CustomerAsync(m, c.CustomerId, c.ContactId);
                var pdf = await _settings.GetAsync<PdfSettings>(PdfSettings.Key);
                m.Fields["SoChungTu"] = c.Number; m.Fields["TieuDe"] = c.Title; m.Fields["NgayKy"] = D(c.SignDate); m.Fields["NgayBatDau"] = D(c.StartDate); m.Fields["NgayKetThuc"] = D(c.EndDate);
                m.Fields["TrangThai"] = c.Status.GetDisplayName(); m.Fields["CongTienHang"] = Money(c.SubTotal); m.Fields["ThueSuat"] = Num(c.VatPercent); m.Fields["TienThue"] = Money(c.VatAmount);
                m.Fields["TongTien"] = Money(c.Total); m.Fields["TongTienBangChu"] = MoneyWords.Vietnamese(c.Total); m.Fields["DieuKhoanThanhToan"] = c.PaymentTerms;
                m.Fields["DieuKhoanChung"] = pdf.ContractClauses; m.Fields["ChuKyThanhToan"] = c.BillingCycle == BillingCycle.None ? "" : c.BillingCycle.GetDisplayName(); m.Fields["GhiChu"] = c.Notes;
                m.Lists["Dong"] = Lines(c.Lines.Select(Row));
                var k = 0;
                m.Lists["Moc"] = c.Milestones.OrderBy(x => x.SortOrder).ThenBy(x => x.DueDate).Select(x => new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["STT"] = (++k).ToString(), ["TenDot"] = x.Name, ["TyLe"] = Num(x.Percent), ["SoTien"] = Money(x.Amount), ["NgayDuKien"] = D(x.DueDate), ["DieuKien"] = x.Condition
                }).ToList();
                m.Title = I18n.T("Hợp đồng {0}", c.Number); m.FileBase = "HopDong_" + c.Number;
                break;
            }
            case "Invoice":
            {
                var i = await _db.Invoices.VisibleTo(user, _db).AsNoTracking().Include(x => x.Lines).ThenInclude(l => l.Product).Include(x => x.Contract).FirstOrDefaultAsync(x => x.Id == id);
                if (i == null) return null;
                await CommonAsync(m, i.BranchId, i.OwnerId); await CustomerAsync(m, i.CustomerId, i.Contract?.ContactId);
                m.Fields["SoChungTu"] = i.FullNumber; m.Fields["KyHieu"] = i.Symbol; m.Fields["SoHoaDon"] = i.Number; m.Fields["NgayChungTu"] = D(i.InvoiceDate); m.Fields["HanThanhToan"] = D(i.DueDate);
                m.Fields["SoHopDong"] = i.Contract?.Number; m.Fields["TrangThai"] = i.Status.GetDisplayName(); m.Fields["CongTienHang"] = Money(i.SubTotal); m.Fields["MaVoucher"] = i.VoucherCode; m.Fields["GiamVoucher"] = i.VoucherDiscount > 0 ? Money(i.VoucherDiscount) : null; m.Fields["ThueSuat"] = Num(i.VatPercent);
                m.Fields["TienThue"] = Money(i.VatAmount); m.Fields["TongTien"] = Money(i.Total); m.Fields["TongTienBangChu"] = MoneyWords.Vietnamese(i.Total);
                var outstanding = Math.Max(0, i.Total - i.PaidAmount);
                m.Fields["DaThu"] = Money(i.PaidAmount); m.Fields["ConPhaiThu"] = Money(outstanding); m.Fields["ConPhaiThuBangChu"] = MoneyWords.Vietnamese(outstanding); m.Fields["GhiChu"] = i.Notes;
                m.Lists["Dong"] = Lines(i.Lines.Select(Row));
                m.Title = I18n.T("Hoá đơn {0}", i.FullNumber); m.FileBase = "HoaDon_" + i.Symbol + "_" + i.Number;
                break;
            }
            case "Payment":
            {
                var p = await _db.Payments.VisibleTo(user, _db).AsNoTracking().Include(x => x.Invoice).Include(x => x.Contract).FirstOrDefaultAsync(x => x.Id == id);
                if (p == null) return null;
                await CommonAsync(m, p.BranchId, p.OwnerId); await CustomerAsync(m, p.CustomerId, null);
                m.Fields["SoChungTu"] = p.Number; m.Fields["NgayChungTu"] = D(p.PaymentDate); m.Fields["SoTien"] = Money(p.Amount); m.Fields["SoTienBangChu"] = MoneyWords.Vietnamese(p.Amount);
                m.Fields["PhuongThuc"] = p.Method; m.Fields["ThamChieu"] = p.Reference; m.Fields["NoiDung"] = p.Notes; m.Fields["SoHoaDon"] = p.Invoice?.FullNumber; m.Fields["SoHopDong"] = p.Contract?.Number;
                m.Title = I18n.T("Phiếu thu {0}", p.Number); m.FileBase = "PhieuThu_" + p.Number;
                break;
            }
            case "Customer":
            {
                var c = await _db.Customers.VisibleTo(user, _db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
                if (c == null) return null;
                await CommonAsync(m, c.BranchId, c.OwnerId); await CustomerAsync(m, c.Id, null);
                var since = DateTime.Today.AddMonths(-12);
                var inv = await _db.Invoices.IgnoreQueryFilters().Where(i => i.CustomerId == id && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid))
                    .Select(i => new { i.InvoiceDate, i.Total, i.PaidAmount }).ToListAsync();
                m.Fields["DoanhThu12Thang"] = Money(inv.Where(i => i.InvoiceDate >= since).Sum(i => i.Total));
                m.Fields["CongNo"] = Money(inv.Sum(i => Math.Max(0, i.Total - i.PaidAmount)));
                m.Fields["SoHopDongHieuLuc"] = (await _db.Contracts.IgnoreQueryFilters().CountAsync(x => x.CustomerId == id && x.Status == ContractStatus.Active)).ToString();
                m.Title = c.Name; m.FileBase = "KhachHang_" + c.Code;
                break;
            }
            case "Opportunity":
            {
                var o = await _db.Opportunities.VisibleTo(user, _db).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
                if (o == null) return null;
                await CommonAsync(m, o.BranchId, o.OwnerId); await CustomerAsync(m, o.CustomerId, o.ContactId);
                m.Fields["TenCoHoi"] = o.Name; m.Fields["GiaiDoan"] = o.Stage.GetDisplayName(); m.Fields["GiaTri"] = Money(o.Amount); m.Fields["GiaTriBangChu"] = MoneyWords.Vietnamese(o.Amount);
                m.Fields["NgayDuKienChot"] = D(o.ExpectedCloseDate); m.Fields["MoTa"] = o.Description;
                m.Title = o.Name; m.FileBase = "CoHoi_" + o.Id;
                break;
            }
            case "Ticket":
            {
                var t = await _db.Tickets.VisibleTo(user, _db).AsNoTracking().Include(x => x.Owner).Include(x => x.Product).FirstOrDefaultAsync(x => x.Id == id);
                if (t == null) return null;
                await CommonAsync(m, t.BranchId, t.OwnerId); await CustomerAsync(m, t.CustomerId, t.ContactId);
                m.Fields["SoChungTu"] = t.Number; m.Fields["TieuDe"] = t.Subject; m.Fields["MoTa"] = t.Description; m.Fields["MucDoUuTien"] = t.Priority.GetDisplayName();
                m.Fields["TrangThai"] = t.Status.GetDisplayName(); m.Fields["NgayTiepNhan"] = t.CreatedAt.ToString("dd/MM/yyyy HH:mm"); m.Fields["HanGiaiQuyet"] = t.ResolveDueAt.ToString("dd/MM/yyyy HH:mm");
                m.Fields["NguoiXuLy"] = t.Owner?.FullName; m.Fields["SanPham"] = t.Product?.Name;
                m.Title = I18n.T("Phiếu hỗ trợ {0}", t.Number); m.FileBase = "PhieuHoTro_" + t.Number;
                break;
            }
            default: return null;
        }
        m.FileBase = PdfService.SafeFileName(m.FileBase);
        return m;
    }
}

/// <summary>Sinh file mẫu Word ví dụ cho từng loại chứng từ (đủ bố cục và biến) để người dùng tải về chỉnh sửa</summary>
public static class SampleTemplates
{
    private static Paragraph P(string text, bool bold = false, int size = 0, JustificationValues? align = null, bool italic = false, int after = 60)
    {
        var rp = new RunProperties();
        if (bold) rp.Append(new Bold());
        if (italic) rp.Append(new Italic());
        if (size > 0) rp.Append(new FontSize { Val = (size * 2).ToString() });
        var pp = new ParagraphProperties(new SpacingBetweenLines { After = after.ToString() });
        if (align != null) pp.Append(new Justification { Val = align.Value });
        return new Paragraph(pp, new Run(rp, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static TableCell Cell(string text, bool bold = false, string? width = null, JustificationValues? align = null, string? fill = null)
    {
        var tcp = new TableCellProperties();
        if (width != null) tcp.Append(new TableCellWidth { Width = width, Type = TableWidthUnitValues.Pct });
        if (fill != null) tcp.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = fill, Color = "auto" });
        var para = P(text, bold, 0, align, after: 0);
        return new TableCell(tcp, para);
    }

    private static W.Table Grid(params string[][] rows) => Table(true, rows, new[] { "1400", "3600" });

    private static W.Table Table(bool borders, string[][] rows, string[]? widths = null, int headerRows = 0, JustificationValues[]? aligns = null, bool shadeHeader = true)
    {
        var props = new TableProperties(new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }, new TableLayout { Type = TableLayoutValues.Fixed });
        if (borders)
        {
            BorderType B<T>() where T : BorderType, new() => new T { Val = BorderValues.Single, Size = 4, Color = "999999" };
            props.Append(new TableBorders(B<TopBorder>(), B<BottomBorder>(), B<LeftBorder>(), B<RightBorder>(), B<InsideHorizontalBorder>(), B<InsideVerticalBorder>()));
        }
        var t = new W.Table(props);
        // Lưới cột (twip) – LibreOffice dựa vào lưới này để chia độ rộng cột; vùng chữ A4 lề 2,5 / 2 cm ≈ 9354 twip
        var cols = rows.Max(r => r.Length);
        var grid = new TableGrid();
        for (var c = 0; c < cols; c++)
            grid.Append(new GridColumn { Width = (widths != null && c < widths.Length ? int.Parse(widths[c]) * 9354 / 5000 : 9354 / cols).ToString() });
        t.Append(grid);
        for (var r = 0; r < rows.Length; r++)
        {
            var tr = new TableRow();
            for (var c = 0; c < rows[r].Length; c++)
                tr.Append(Cell(rows[r][c], r < headerRows, widths?[c], aligns?[c], r < headerRows && shadeHeader ? "D9E2F3" : null));
            t.Append(tr);
        }
        return t;
    }

    public static byte[] Build(DocTypeDef def)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var styles = main.AddNewPart<StyleDefinitionsPart>();
            styles.Styles = new Styles(new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman", ComplexScript = "Times New Roman", EastAsia = "Times New Roman" }, new FontSize { Val = "24" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "60", Line = "264", LineRule = LineSpacingRuleValues.Auto }))));
            var body = new Body();
            // Đầu chứng từ: bên bán
            body.Append(P("{{CongTy}}", true, 13));
            body.Append(P("MST: {{MSTCongTy}} – ĐT: {{DienThoaiCongTy}}"));
            body.Append(P("Địa chỉ: {{DiaChiCongTy}}", after: 240));
            var center = JustificationValues.Center;
            var right = JustificationValues.Right;
            var left = JustificationValues.Left;
            switch (def.Key)
            {
                case "Quote":
                    body.Append(P("BẢNG BÁO GIÁ", true, 16, center));
                    body.Append(P("Số: {{SoChungTu}} – Ngày {{NgayChungTu}} – Hiệu lực đến {{HieuLucDen}}", false, 0, center, true, 240));
                    break;
                case "Contract":
                    body.Append(P("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", true, 0, center, after: 0));
                    body.Append(P("Độc lập – Tự do – Hạnh phúc", true, 0, center, after: 240));
                    body.Append(P("HỢP ĐỒNG {{TieuDe}}", true, 16, center));
                    body.Append(P("Số: {{SoChungTu}}", false, 0, center, true, 240));
                    body.Append(P("Hôm nay, ngày {{NgayKy}}, chúng tôi gồm:"));
                    break;
                case "Invoice":
                    body.Append(P("ĐỀ NGHỊ THANH TOÁN", true, 16, center));
                    body.Append(P("Hoá đơn {{SoChungTu}} – Ngày {{NgayChungTu}} – Hạn thanh toán {{HanThanhToan}}", false, 0, center, true, 240));
                    break;
                case "Payment":
                    body.Append(P("PHIẾU THU", true, 16, center));
                    body.Append(P("Số: {{SoChungTu}} – Ngày {{NgayChungTu}}", false, 0, center, true, 240));
                    break;
                case "Ticket":
                    body.Append(P("BIÊN BẢN XỬ LÝ YÊU CẦU HỖ TRỢ", true, 16, center));
                    body.Append(P("Số phiếu: {{SoChungTu}} – Tiếp nhận {{NgayTiepNhan}}", false, 0, center, true, 240));
                    break;
                case "Opportunity":
                    body.Append(P("THƯ CHÀO HÀNG", true, 16, center, after: 240));
                    break;
                default:
                    body.Append(P("{{CongTy}}, ngày {{Ngay}} tháng {{Thang}} năm {{Nam}}", false, 0, right, true, 240));
                    break;
            }
            // Thông tin khách hàng
            if (def.Key == "Contract")
            {
                body.Append(P("BÊN A (Khách hàng): {{KhachHang}}", true));
                body.Append(P("{{DinhDanh}} – Địa chỉ: {{DiaChi}}"));
                body.Append(P("Đại diện: {{NguoiLienHe}} – Chức vụ: {{ChucVuLienHe}}", after: 120));
                body.Append(P("BÊN B (Bên bán): {{CongTy}}", true));
                body.Append(P("Mã số thuế: {{MSTCongTy}} – Địa chỉ: {{DiaChiCongTy}}"));
                body.Append(P("Đại diện: {{DaiDienCongTy}} – Tài khoản: {{TaiKhoanCongTy}}", after: 240));
                body.Append(P("Điều 1. Hàng hoá / dịch vụ", true));
            }
            else
            {
                body.Append(Grid(
                    new[] { "Khách hàng", "{{KhachHang}} ({{MaKH}})" },
                    new[] { "Mã số thuế", "{{MaSoThue}}" },
                    new[] { "Địa chỉ", "{{DiaChi}}" },
                    new[] { "Người liên hệ", "{{NguoiLienHe}} – {{ChucVuLienHe}} – {{DienThoaiLienHe}}" }));
                body.Append(P("", after: 120));
            }
            // Nội dung riêng theo loại
            if (def.Lists.Any(l => l.List == "Dong"))
            {
                var quote = def.Key == "Quote";
                var head = quote ? new[] { "STT", "Mã hàng", "Tên hàng hoá / dịch vụ", "ĐVT", "SL", "Đơn giá", "CK %", "Thành tiền" } : new[] { "STT", "Mã hàng", "Tên hàng hoá / dịch vụ", "ĐVT", "SL", "Đơn giá", "Thành tiền" };
                var row = quote
                    ? new[] { "{{Dong.STT}}", "{{Dong.MaHang}}", "{{Dong.TenHang}}", "{{Dong.DonViTinh}}", "{{Dong.SoLuong}}", "{{Dong.DonGia}}", "{{Dong.ChietKhau}}", "{{Dong.ThanhTien}}" }
                    : new[] { "{{Dong.STT}}", "{{Dong.MaHang}}", "{{Dong.TenHang}}", "{{Dong.DonViTinh}}", "{{Dong.SoLuong}}", "{{Dong.DonGia}}", "{{Dong.ThanhTien}}" };
                var widths = quote ? new[] { "340", "580", "1360", "480", "300", "750", "360", "830" } : new[] { "340", "600", "1660", "480", "320", "750", "850" };
                // STT giữa; mã, tên, ĐVT trái; số lượng, đơn giá, chiết khấu, thành tiền phải
                var aligns = head.Select((_, i) => i == 0 ? center : i <= 3 ? left : right).ToArray();
                body.Append(Table(true, new[] { head, row }, widths, 1, aligns));
                body.Append(P("", after: 60));
                var totals = new List<string[]> { new[] { "Cộng tiền hàng", "{{CongTienHang}}" } };
                if (quote) totals.Add(new[] { "Chiết khấu ({{TyLeChietKhau}}%)", "{{ChietKhau}}" });
                totals.Add(new[] { "Thuế GTGT ({{ThueSuat}}%)", "{{TienThue}}" });
                totals.Add(new[] { "TỔNG CỘNG", "{{TongTien}}" });
                if (def.Key == "Invoice") { totals.Add(new[] { "Đã thu", "{{DaThu}}" }); totals.Add(new[] { "Còn phải thu", "{{ConPhaiThu}}" }); }
                body.Append(Table(false, totals.ToArray(), new[] { "3500", "1500" }, 0, new[] { right, right }));
                body.Append(P("Bằng chữ: {{TongTienBangChu}}", false, 0, null, true, 240));
            }
            switch (def.Key)
            {
                case "Quote":
                    body.Append(P("Điều khoản:", true)); body.Append(P("{{DieuKhoan}}", after: 240));
                    break;
                case "Contract":
                    body.Append(P("Điều 2. Tiến độ thanh toán", true));
                    body.Append(Table(true, new[] { new[] { "Đợt", "Nội dung", "Tỷ lệ %", "Số tiền", "Ngày dự kiến" }, new[] { "{{Moc.STT}}", "{{Moc.TenDot}}", "{{Moc.TyLe}}", "{{Moc.SoTien}}", "{{Moc.NgayDuKien}}" } },
                        new[] { "400", "2100", "600", "1000", "900" }, 1));
                    body.Append(P("Điều khoản thanh toán: {{DieuKhoanThanhToan}}", after: 120));
                    body.Append(P("Điều 3. Điều khoản chung", true)); body.Append(P("{{DieuKhoanChung}}", after: 120));
                    body.Append(P("Hợp đồng có hiệu lực từ {{NgayBatDau}} đến {{NgayKetThuc}}.", after: 240));
                    break;
                case "Invoice":
                    body.Append(P("Đề nghị Quý khách thanh toán số tiền còn phải thu {{ConPhaiThu}} đồng ({{ConPhaiThuBangChu}}) trước ngày {{HanThanhToan}} vào tài khoản: {{TaiKhoanCongTy}}.", after: 240));
                    break;
                case "Payment":
                    body.Append(Grid(new[] { "Số tiền", "{{SoTien}} đồng" }, new[] { "Bằng chữ", "{{SoTienBangChu}}" }, new[] { "Phương thức", "{{PhuongThuc}} – {{ThamChieu}}" },
                        new[] { "Nội dung", "{{NoiDung}}" }, new[] { "Hoá đơn / hợp đồng", "{{SoHoaDon}} {{SoHopDong}}" }));
                    body.Append(P("", after: 240));
                    break;
                case "Ticket":
                    body.Append(Grid(new[] { "Tiêu đề", "{{TieuDe}}" }, new[] { "Sản phẩm", "{{SanPham}}" }, new[] { "Độ ưu tiên", "{{MucDoUuTien}}" }, new[] { "Mô tả", "{{MoTa}}" },
                        new[] { "Người xử lý", "{{NguoiXuLy}}" }, new[] { "Hạn giải quyết", "{{HanGiaiQuyet}}" }, new[] { "Kết quả", "" }));
                    body.Append(P("", after: 240));
                    break;
                case "Opportunity":
                    body.Append(P("Kính gửi {{NguoiLienHe}} – {{KhachHang}},"));
                    body.Append(P("Cảm ơn Quý khách đã quan tâm đến giải pháp \"{{TenCoHoi}}\". Chúng tôi trân trọng gửi đề xuất với giá trị dự kiến {{GiaTri}} đồng ({{GiaTriBangChu}}).", after: 120));
                    body.Append(P("{{MoTa}}", after: 240));
                    break;
                case "Customer":
                    body.Append(P("Kính gửi {{NguoiLienHe}} – {{KhachHang}},"));
                    body.Append(P("Cảm ơn Quý khách đã đồng hành cùng {{CongTy}}. Quý khách hiện là thành viên hạng {{HangThanhVien}} với {{DiemThuong}} điểm thưởng.", after: 120));
                    body.Append(P("Mọi thông tin xin liên hệ {{NhanVien}} – {{EmailNhanVien}}.", after: 240));
                    break;
            }
            // Ký tên
            var signLeft = def.Key is "Contract" ? "ĐẠI DIỆN BÊN A" : def.Key is "Payment" ? "NGƯỜI NỘP TIỀN" : "KHÁCH HÀNG";
            var signRight = def.Key is "Contract" ? "ĐẠI DIỆN BÊN B" : def.Key is "Payment" ? "NGƯỜI THU TIỀN" : "NGƯỜI LẬP";
            body.Append(Table(false, new[] { new[] { signLeft, signRight }, new[] { "(Ký, ghi rõ họ tên)", "(Ký, ghi rõ họ tên)" }, new[] { "", "" }, new[] { "", "" },
                new[] { def.Key == "Contract" ? "{{NguoiLienHe}}" : "", def.Key == "Contract" ? "{{DaiDienCongTy}}" : "{{NhanVien}}" } },
                new[] { "2500", "2500" }, 1, new[] { center, center }, shadeHeader: false));
            body.Append(new SectionProperties(new PageSize { Width = 11906, Height = 16838 }, new PageMargin { Top = 1134, Bottom = 1134, Left = 1418, Right = 1134, Header = 567, Footer = 567 }));
            main.Document = new Document(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }
}
