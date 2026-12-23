using CRM.Web.Models.Entities;

namespace CRM.Web.Infrastructure;

/// <summary>Hiển thị thông tin khách hàng cá nhân: tuổi, sinh nhật, giới tính</summary>
public static class CustomerUi
{
    /// <summary>Chuẩn hoá số CCCD / hộ chiếu: bỏ dấu cách, dấu chấm, gạch ngang; chữ in hoa. Rỗng → null</summary>
    public static string? NormalizeIdNumber(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var s = new string(v.Where(ch => !char.IsWhiteSpace(ch) && ch is not ('.' or '-')).ToArray()).ToUpperInvariant();
        return s.Length == 0 ? null : s;
    }

    public static int? Age(DateTime? birth, DateTime? today = null)
    {
        if (birth is not DateTime b) return null;
        var t = (today ?? DateTime.Today).Date;
        var age = t.Year - b.Year;
        if (b.Date > t.AddYears(-age)) age--;
        return age < 0 ? null : age;
    }

    /// <summary>Số ngày tới sinh nhật kế tiếp (0 = hôm nay); 29/2 tính vào 28/2 năm không nhuận</summary>
    public static int? DaysToBirthday(DateTime? birth, DateTime? today = null)
    {
        if (birth is not DateTime b) return null;
        var t = (today ?? DateTime.Today).Date;
        DateTime On(int year) => new(year, b.Month, b.Month == 2 && b.Day == 29 && !DateTime.IsLeapYear(year) ? 28 : b.Day);
        var next = On(t.Year);
        if (next < t) next = On(t.Year + 1);
        return (next - t).Days;
    }

    /// <summary>"Nữ · 34 tuổi · SN 12/05" – các phần trống được bỏ qua</summary>
    public static string PersonLine(Customer c)
    {
        var parts = new List<string>();
        if (c.Gender is Gender g) parts.Add(g.GetDisplayName());
        if (Age(c.BirthDate) is int a) parts.Add(I18n.T("{0} tuổi", a));
        if (c.BirthDate is DateTime b) parts.Add(I18n.T("SN {0}", b.ToString("dd/MM")));
        return string.Join(" · ", parts);
    }
}
