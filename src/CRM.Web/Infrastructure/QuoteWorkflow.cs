using CRM.Web.Data;
using CRM.Web.Models.Entities;

namespace CRM.Web.Infrastructure;

public record QuoteStatusResult(bool Ok, string? Error, string? Warning);

/// <summary>
/// Chuyển trạng thái báo giá (dùng chung cho nhân viên và khách chấp nhận trên cổng): chặn khi chiết khấu chưa duyệt, kiểm tra hạn mức tín dụng
/// khi chấp nhận, đồng bộ lượt dùng voucher, chấp nhận → cơ hội chuyển "Đàm phán" và cập nhật giá trị.
/// </summary>
public class QuoteWorkflow
{
    private readonly CrmDbContext _db;
    private readonly CreditService _credit;
    private readonly VoucherService _vouchers;
    public QuoteWorkflow(CrmDbContext db, CreditService credit, VoucherService vouchers) { _db = db; _credit = credit; _vouchers = vouchers; }

    public async Task<QuoteStatusResult> SetStatusAsync(Quote q, QuoteStatus status, int? userId)
    {
        if (status is QuoteStatus.Sent or QuoteStatus.Accepted && q.ApprovalStatus is QuoteApproval.Pending or QuoteApproval.Rejected)
            return new(false, I18n.T("Báo giá có chiết khấu vượt hạn mức chưa được duyệt – chưa thể gửi / chốt với khách hàng."), null);
        string? warning = null;
        if (status == QuoteStatus.Accepted)
        {
            var (allowed, w) = await _credit.GateAsync(q.CustomerId, q.Total, nameof(Quote), q.Id, true);
            if (!allowed) return new(false, w, null);
            warning = w;
        }
        q.Status = status;
        var voucherError = await _vouchers.SyncAsync(q, userId);
        if (voucherError != null) warning = warning == null ? voucherError : warning + " " + voucherError;
        if (status == QuoteStatus.Accepted && q.OpportunityId.HasValue)
        {
            var o = await _db.Opportunities.FindAsync(q.OpportunityId);
            if (o != null && !o.IsClosed)
            {
                o.Amount = q.Total - q.VatAmount; // doanh thu trước thuế
                if (o.Stage < OpportunityStage.Negotiation) { o.Stage = OpportunityStage.Negotiation; o.Probability = (int)o.Stage; }
            }
        }
        await _db.SaveChangesAsync();
        return new(true, null, warning);
    }
}
