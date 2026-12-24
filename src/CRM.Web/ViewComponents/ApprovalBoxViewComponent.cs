using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.ViewComponents;

public class ApprovalBoxModel
{
    public ApprovalKind Kind { get; set; }
    public string EntityType { get; set; } = "";
    public int EntityId { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Chứng từ cần được duyệt trước khi làm bước tiếp (ký / phát hành / chốt)</summary>
    public bool Required { get; set; }
    /// <summary>Chỉ cảnh báo, không chặn (hạn mức tín dụng ở chế độ cảnh báo)</summary>
    public bool WarnOnly { get; set; }
    public string? Message { get; set; }
    public List<string> Levels { get; set; } = new();
    public ApprovalRequest? Latest { get; set; }
    /// <summary>Đề nghị gần nhất đã duyệt đúng số tiền hiện tại</summary>
    public bool Approved => Latest is { Status: ApprovalStatus.Approved } && Latest.Amount == Amount;
}

/// <summary>Khối trạng thái duyệt trên trang chứng từ: @await Component.InvokeAsync("ApprovalBox", new { type = "Contract", id = c.Id })</summary>
public class ApprovalBoxViewComponent : ViewComponent
{
    private readonly CrmDbContext _db;
    private readonly ApprovalService _approvals;
    private readonly CreditService _credit;
    public ApprovalBoxViewComponent(CrmDbContext db, ApprovalService approvals, CreditService credit) { _db = db; _approvals = approvals; _credit = credit; }

    public async Task<IViewComponentResult> InvokeAsync(string type, int id)
    {
        var policy = await _approvals.PolicyAsync();
        var m = new ApprovalBoxModel { EntityType = type, EntityId = id };
        switch (type)
        {
            case nameof(Contract):
            {
                var c = await _db.Contracts.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Status, x.Total }).FirstOrDefaultAsync();
                if (c == null) return Content("");
                m.Kind = ApprovalKind.Contract; m.Amount = c.Total;
                var levels = policy.LevelsFor(ApprovalKind.Contract, c.Total);
                m.Required = c.Status == ContractStatus.Draft && levels.Count > 0;
                m.Levels = levels.Select(l => l.Label ?? "").ToList();
                if (m.Required) m.Message = I18n.T("Hợp đồng giá trị {0} đ cần được duyệt {1} cấp trước khi ký.", c.Total.ToMoney(), levels.Count);
                break;
            }
            case nameof(Invoice):
            case nameof(Quote):
            {
                var cp = await _credit.PolicyAsync();
                m.Kind = ApprovalKind.CreditOverride;
                int? customerId; bool open;
                if (type == nameof(Invoice))
                {
                    var i = await _db.Invoices.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Status, x.Total, x.CustomerId }).FirstOrDefaultAsync();
                    if (i == null) return Content("");
                    m.Amount = i.Total; customerId = i.CustomerId; open = i.Status == InvoiceStatus.Draft;
                }
                else
                {
                    var q = await _db.Quotes.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Status, x.Total, x.CustomerId }).FirstOrDefaultAsync();
                    if (q == null) return Content("");
                    m.Amount = q.Total; customerId = q.CustomerId; open = cp.CheckQuotes && q.Status is QuoteStatus.Draft or QuoteStatus.Sent;
                }
                if (cp.Enabled && open && customerId is int cid)
                {
                    var chk = await _credit.CheckAsync(cid, m.Amount, type == nameof(Invoice) ? id : null);
                    if (chk.Exceeded)
                    {
                        m.Message = chk.Message;
                        m.WarnOnly = !cp.Block;
                        var levels = policy.LevelsFor(ApprovalKind.CreditOverride, chk.Overrun);
                        m.Required = cp.Block && levels.Count > 0;
                        m.Levels = levels.Select(l => l.Label ?? "").ToList();
                    }
                }
                break;
            }
            default: return Content("");
        }
        m.Latest = await _approvals.LatestAsync(m.Kind, type, id);
        if (!m.Required && m.Message == null && m.Latest == null) return Content("");
        return View(m);
    }
}
