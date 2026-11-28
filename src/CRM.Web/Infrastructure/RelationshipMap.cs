using CRM.Web.Models.Entities;

namespace CRM.Web.Infrastructure;

/// <summary>Bản đồ quan hệ khách hàng doanh nghiệp: sơ đồ tổ chức, hội đồng mua hàng, đánh giá độ phủ quan hệ của cơ hội</summary>
public static class RelationshipMap
{
    public static string StrengthText(int s) => I18n.T(s switch
    {
        1 => "Chưa quen", 2 => "Biết nhau", 3 => "Quan hệ tốt", 4 => "Thân thiết", _ => "Rất tin tưởng"
    });

    public static string AttitudeCss(ContactAttitude? a) => a switch
    {
        ContactAttitude.Supporter => "success", ContactAttitude.Opponent => "danger", ContactAttitude.Neutral => "secondary", _ => "light"
    };

    public static string RoleShort(BuyingRole r) => I18n.T(r switch
    {
        BuyingRole.DecisionMaker => "Quyết định", BuyingRole.EconomicBuyer => "Ngân sách", BuyingRole.Influencer => "Ảnh hưởng", BuyingRole.Champion => "Ủng hộ nội bộ",
        BuyingRole.TechnicalEvaluator => "Kỹ thuật", BuyingRole.EndUser => "Sử dụng", _ => "Gác cổng"
    });

    /// <summary>Một nút trong sơ đồ tổ chức</summary>
    public class Node
    {
        public Contact Contact { get; init; } = null!;
        public List<Node> Children { get; } = new();
    }

    /// <summary>Dựng cây theo "Báo cáo cho" (người không có cấp trên trong danh sách là gốc)</summary>
    public static List<Node> Tree(IEnumerable<Contact> contacts)
    {
        var list = contacts.ToList();
        var nodes = list.ToDictionary(c => c.Id, c => new Node { Contact = c });
        var roots = new List<Node>();
        foreach (var n in nodes.Values)
        {
            var p = n.Contact.ReportsToId;
            if (p.HasValue && p != n.Contact.Id && nodes.TryGetValue(p.Value, out var parent) && !IsAncestor(nodes, n.Contact.Id, p.Value)) parent.Children.Add(n);
            else roots.Add(n);
        }
        void Sort(List<Node> l) { l.Sort((a, b) => Rank(a.Contact).CompareTo(Rank(b.Contact)) is var r && r != 0 ? r : string.Compare(a.Contact.FullName, b.Contact.FullName, StringComparison.CurrentCulture)); foreach (var x in l) Sort(x.Children); }
        Sort(roots);
        return roots;
    }

    private static int Rank(Contact c) => c.BuyingRole switch { BuyingRole.DecisionMaker => 0, BuyingRole.EconomicBuyer => 1, BuyingRole.Champion => 2, null => 9, _ => 5 };

    /// <summary>child có phải tổ tiên của candidateParent (tránh vòng)</summary>
    private static bool IsAncestor(Dictionary<int, Node> nodes, int child, int candidateParent)
    {
        var seen = new HashSet<int>();
        for (int? p = candidateParent; p.HasValue && seen.Add(p.Value); p = nodes.TryGetValue(p.Value, out var n) ? n.Contact.ReportsToId : null)
            if (p == child) return true;
        return false;
    }

    public record Warning(string Level, string Text);

    /// <summary>Đánh giá độ phủ quan hệ của hội đồng mua hàng (cảnh báo rủi ro)</summary>
    public static List<Warning> Assess(IReadOnlyCollection<OpportunityContact> committee)
    {
        var w = new List<Warning>();
        if (committee.Count == 0) { w.Add(new("danger", I18n.T("Chưa xác định ai tham gia quyết định mua – thêm người liên hệ vào hội đồng mua hàng."))); return w; }
        var dm = committee.Where(c => c.Role is BuyingRole.DecisionMaker or BuyingRole.EconomicBuyer).ToList();
        if (dm.Count == 0) w.Add(new("danger", I18n.T("Chưa tiếp cận người quyết định / người duyệt ngân sách.")));
        else
        {
            if (dm.All(c => c.Attitude == ContactAttitude.Opponent)) w.Add(new("danger", I18n.T("Người quyết định đang phản đối – cần kế hoạch xử lý.")));
            else if (dm.All(c => c.Attitude != ContactAttitude.Supporter)) w.Add(new("warning", I18n.T("Người quyết định chưa ủng hộ.")));
            if (dm.All(c => (c.Contact?.RelationshipStrength ?? 0) <= 2)) w.Add(new("warning", I18n.T("Quan hệ với người quyết định còn yếu (độ thân thiết ≤ 2).")));
        }
        if (!committee.Any(c => c.Role == BuyingRole.Champion || (c.Attitude == ContactAttitude.Supporter && c.Influence >= 2)))
            w.Add(new("warning", I18n.T("Chưa có người ủng hộ nội bộ có ảnh hưởng.")));
        var blockers = committee.Where(c => c.Attitude == ContactAttitude.Opponent && c.Influence >= 3).ToList();
        if (blockers.Count > 0) w.Add(new("danger", I18n.T("Có {0} người ảnh hưởng cao đang phản đối: {1}.", blockers.Count, string.Join(", ", blockers.Select(b => b.Contact?.FullName)))));
        if (committee.Count == 1) w.Add(new("warning", I18n.T("Chỉ có một đầu mối – rủi ro khi người này nghỉ hoặc đổi vị trí.")));
        if (w.Count == 0) w.Add(new("success", I18n.T("Độ phủ quan hệ tốt: đã có người quyết định ủng hộ và người ủng hộ nội bộ.")));
        return w;
    }

    /// <summary>Điểm độ phủ 0–100: người quyết định (40), thái độ ủng hộ có trọng số ảnh hưởng (40), người ủng hộ nội bộ (20)</summary>
    public static int CoverageScore(IReadOnlyCollection<OpportunityContact> committee)
    {
        if (committee.Count == 0) return 0;
        var score = 0.0;
        var dm = committee.Where(c => c.Role is BuyingRole.DecisionMaker or BuyingRole.EconomicBuyer).ToList();
        if (dm.Count > 0) score += dm.Max(c => c.Attitude switch { ContactAttitude.Supporter => 40, ContactAttitude.Neutral => 20, _ => 5 });
        var weight = committee.Sum(c => c.Influence);
        score += 40.0 * committee.Sum(c => c.Influence * (c.Attitude switch { ContactAttitude.Supporter => 1.0, ContactAttitude.Neutral => 0.5, _ => 0 })) / Math.Max(1, weight);
        if (committee.Any(c => c.Role == BuyingRole.Champion)) score += 20;
        return (int)Math.Round(Math.Min(100, score));
    }
}
