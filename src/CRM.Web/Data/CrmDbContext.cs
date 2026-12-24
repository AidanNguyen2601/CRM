using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Data;

public class CrmDbContext : DbContext
{
    private readonly BranchScope? _scope;

    public CrmDbContext(DbContextOptions<CrmDbContext> options, BranchScope? scope = null) : base(options) => _scope = scope;

    // Tham số cho bộ lọc theo đơn vị (EF đọc lại mỗi lần truy vấn)
    private bool BranchFilterOff => _scope == null || !_scope.Active;
    private int[] BranchFilterIds => _scope?.Ids ?? Array.Empty<int>();

    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<TaskChecklistItem> TaskChecklistItems => Set<TaskChecklistItem>();
    public DbSet<TaskComment> TaskComments => Set<TaskComment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    /// <summary>Người dùng thuộc các đơn vị trong phạm vi đang xem (dùng cho danh sách chọn người phụ trách, KPI, báo cáo theo người)</summary>
    public IQueryable<AppUser> UsersInScope => _scope == null ? Users : _scope.Users(Users);

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<QuoteLine> QuoteLines => Set<QuoteLine>();
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();
    public DbSet<BusinessPlan> BusinessPlans => Set<BusinessPlan>();
    public DbSet<BusinessPlanLine> BusinessPlanLines => Set<BusinessPlanLine>();
    public DbSet<BusinessPlanCost> BusinessPlanCosts => Set<BusinessPlanCost>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractLine> ContractLines => Set<ContractLine>();
    public DbSet<ContractMilestone> ContractMilestones => Set<ContractMilestone>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<SalesTarget> SalesTargets => Set<SalesTarget>();
    public DbSet<CustomReport> CustomReports => Set<CustomReport>();
    public DbSet<ReportAccess> ReportAccesses => Set<ReportAccess>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignMember> CampaignMembers => Set<CampaignMember>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<LoginLog> LoginLogs => Set<LoginLog>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RecordShare> RecordShares => Set<RecordShare>();

    public DbSet<AutomationRule> AutomationRules => Set<AutomationRule>();
    public DbSet<AutomationLog> AutomationLogs => Set<AutomationLog>();
    public DbSet<PriceList> PriceLists => Set<PriceList>();
    public DbSet<PriceListItem> PriceListItems => Set<PriceListItem>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<EntityTag> EntityTags => Set<EntityTag>();
    public DbSet<CustomFieldDef> CustomFieldDefs => Set<CustomFieldDef>();
    public DbSet<CustomFieldValue> CustomFieldValues => Set<CustomFieldValue>();
    public DbSet<KbArticle> KbArticles => Set<KbArticle>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<ConsentRecord> ConsentRecords => Set<ConsentRecord>();
    public DbSet<DataSubjectRequest> DataSubjectRequests => Set<DataSubjectRequest>();
    public DbSet<OpportunityContact> OpportunityContacts => Set<OpportunityContact>();
    public DbSet<Journey> Journeys => Set<Journey>();
    public DbSet<ChannelIdentity> ChannelIdentities => Set<ChannelIdentity>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherRedemption> VoucherRedemptions => Set<VoucherRedemption>();
    public DbSet<BankStatement> BankStatements => Set<BankStatement>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();
    public DbSet<ApprovalDelegation> ApprovalDelegations => Set<ApprovalDelegation>();
    public DbSet<QuoteResponse> QuoteResponses => Set<QuoteResponse>();
    public DbSet<ReferralReward> ReferralRewards => Set<ReferralReward>();
    public DbSet<CustomerAsset> CustomerAssets => Set<CustomerAsset>();
    public DbSet<AssetVisit> AssetVisits => Set<AssetVisit>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<ComplaintLine> ComplaintLines => Set<ComplaintLine>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Competitor> Competitors => Set<Competitor>();
    public DbSet<OpportunityCompetitor> OpportunityCompetitors => Set<OpportunityCompetitor>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryLine> DeliveryLines => Set<DeliveryLine>();
    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();
    public DbSet<StockDocumentLine> StockDocumentLines => Set<StockDocumentLine>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<JourneyStep> JourneySteps => Set<JourneyStep>();
    public DbSet<JourneyEnrollment> JourneyEnrollments => Set<JourneyEnrollment>();
    public DbSet<JourneyLog> JourneyLogs => Set<JourneyLog>();
    public DbSet<UpsellAction> UpsellActions => Set<UpsellAction>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<ContractPaymentPlan> ContractPaymentPlans => Set<ContractPaymentPlan>();
    public DbSet<PaymentScheduleItem> PaymentScheduleItems => Set<PaymentScheduleItem>();
    public DbSet<WebForm> WebForms => Set<WebForm>();
    public DbSet<InboundMessage> InboundMessages => Set<InboundMessage>();
    public DbSet<NpsSurvey> NpsSurveys => Set<NpsSurvey>();
    public DbSet<NpsResponse> NpsResponses => Set<NpsResponse>();

    /// <summary>Sự kiện nghiệp vụ phát sinh trong lần lưu (để chạy quy tắc tự động sau khi lưu)</summary>
    public List<(AutomationTrigger Trigger, object Entity)> PendingEvents { get; } = new();

    /// <summary>Tắt ghi nhật ký thay đổi (nạp dữ liệu mẫu số lượng lớn)</summary>
    public bool SuppressAudit { get; set; }
    /// <summary>Người đang thao tác (null ngoài request)</summary>
    public (int? Id, string? Name, string? Ip) Actor => _scope?.Actor ?? (null, null, null);

    public DbSet<SalesPlan> SalesPlans => Set<SalesPlan>();
    public DbSet<SalesPlanMonth> SalesPlanMonths => Set<SalesPlanMonth>();
    public DbSet<SalesPlanProduct> SalesPlanProducts => Set<SalesPlanProduct>();
    public DbSet<SalesPlanMember> SalesPlanMembers => Set<SalesPlanMember>();
    public DbSet<SalesPlanAction> SalesPlanActions => Set<SalesPlanAction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>().HasIndex(x => x.Username).IsUnique();
        modelBuilder.Entity<Customer>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Customer>().HasIndex(x => x.RfmSegment);
        modelBuilder.Entity<Product>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Quote>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<CatalogItem>().HasIndex(x => new { x.Group, x.Name }).IsUnique();
        modelBuilder.Entity<CatalogItem>().HasIndex(x => new { x.Group, x.Code }).IsUnique();
        modelBuilder.Entity<CatalogItem>().Property(x => x.Code).IsRequired();
        modelBuilder.Entity<BusinessPlan>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<BusinessPlan>().HasIndex(x => x.Status);
        modelBuilder.Entity<BusinessPlan>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<BusinessPlan>().HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById);
        modelBuilder.Entity<Contract>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Contract>().HasIndex(x => x.Status);
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.Symbol, x.Number }).IsUnique();
        modelBuilder.Entity<Invoice>().HasIndex(x => x.Status);
        modelBuilder.Entity<Payment>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Attachment>().HasIndex(x => new { x.TargetType, x.TargetId });
        modelBuilder.Entity<SalesTarget>().HasIndex(x => new { x.UserId, x.Year, x.Month }).IsUnique();
        modelBuilder.Entity<Ticket>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Ticket>().HasIndex(x => new { x.Status, x.OwnerId });
        modelBuilder.Entity<Ticket>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Ticket>().HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById);
        modelBuilder.Entity<Activity>().HasOne(x => x.Ticket).WithMany(t => t.Tasks).HasForeignKey(x => x.TicketId);
        modelBuilder.Entity<Activity>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Activity>().HasOne(x => x.AssignedBy).WithMany().HasForeignKey(x => x.AssignedById);
        modelBuilder.Entity<TaskChecklistItem>().HasOne(x => x.Activity).WithMany(a => a.Checklist).HasForeignKey(x => x.ActivityId);
        modelBuilder.Entity<TaskComment>().HasOne(x => x.Activity).WithMany(a => a.Comments).HasForeignKey(x => x.ActivityId);
        modelBuilder.Entity<Notification>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<Notification>().HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId);
        modelBuilder.Entity<Notification>().HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
        modelBuilder.Entity<Notification>().HasIndex(x => new { x.UserId, x.Key });
        modelBuilder.Entity<SalesTarget>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<Opportunity>().HasIndex(x => x.Stage);
        modelBuilder.Entity<Activity>().HasIndex(x => new { x.OwnerId, x.Status, x.DueDate });
        modelBuilder.Entity<Campaign>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Campaign>().HasIndex(x => x.Status);
        modelBuilder.Entity<CampaignMember>().HasIndex(x => new { x.CampaignId, x.Status });
        modelBuilder.Entity<CampaignMember>().HasOne(x => x.Campaign).WithMany(c => c.Members).HasForeignKey(x => x.CampaignId);

        // ---- Nền tảng: nhật ký, bảo mật, email, phân quyền, chia sẻ ----
        modelBuilder.Entity<AuditLog>().HasIndex(x => new { x.EntityType, x.EntityId });
        modelBuilder.Entity<AuditLog>().HasIndex(x => x.At);
        modelBuilder.Entity<LoginLog>().HasIndex(x => x.At);
        modelBuilder.Entity<LoginLog>().HasIndex(x => x.UserId);
        modelBuilder.Entity<PasswordResetToken>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<PasswordResetToken>().HasIndex(x => x.TokenHash).IsUnique();
        modelBuilder.Entity<EmailMessage>().HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById);
        modelBuilder.Entity<EmailMessage>().HasIndex(x => new { x.Status, x.CreatedAt });
        modelBuilder.Entity<EmailMessage>().HasIndex(x => new { x.RelatedType, x.RelatedId });
        modelBuilder.Entity<EmailMessage>().HasIndex(x => x.CustomerId);
        modelBuilder.Entity<EmailTemplate>().HasIndex(x => x.Code);
        modelBuilder.Entity<RolePermission>().HasIndex(x => new { x.Role, x.Permission }).IsUnique();
        modelBuilder.Entity<RecordShare>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<RecordShare>().HasIndex(x => new { x.EntityType, x.EntityId, x.UserId }).IsUnique();

        // ---- Vận hành bán hàng: tự động hoá, bảng giá, nhãn, trường tùy biến ----
        modelBuilder.Entity<AutomationRule>().HasOne(x => x.AssigneeUser).WithMany().HasForeignKey(x => x.AssigneeUserId);
        modelBuilder.Entity<AutomationRule>().HasIndex(x => new { x.Trigger, x.IsActive });
        modelBuilder.Entity<AutomationLog>().HasIndex(x => new { x.RuleId, x.EntityType, x.EntityId, x.Key }).IsUnique();
        modelBuilder.Entity<PriceListItem>().HasOne(x => x.PriceList).WithMany(p => p.Items).HasForeignKey(x => x.PriceListId);
        modelBuilder.Entity<PriceListItem>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<PriceListItem>().HasIndex(x => new { x.PriceListId, x.ProductId }).IsUnique();
        modelBuilder.Entity<Customer>().HasOne(x => x.PriceList).WithMany().HasForeignKey(x => x.PriceListId);
        modelBuilder.Entity<Quote>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Quote>().HasOne(x => x.DiscountApprovedBy).WithMany().HasForeignKey(x => x.DiscountApprovedById);
        modelBuilder.Entity<Tag>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<EntityTag>().HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId);
        modelBuilder.Entity<EntityTag>().HasIndex(x => new { x.TagId, x.EntityType, x.EntityId }).IsUnique();
        modelBuilder.Entity<EntityTag>().HasIndex(x => new { x.EntityType, x.EntityId });
        modelBuilder.Entity<CustomFieldDef>().HasIndex(x => x.EntityType);
        modelBuilder.Entity<CustomFieldValue>().HasOne(x => x.Field).WithMany().HasForeignKey(x => x.FieldId);
        modelBuilder.Entity<CustomFieldValue>().HasIndex(x => new { x.FieldId, x.EntityId }).IsUnique();

        // ---- Chăm sóc khách hàng nâng cao: kho kiến thức, email đến, NPS ----
        modelBuilder.Entity<KbArticle>().HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
        modelBuilder.Entity<KbArticle>().HasIndex(x => x.Category);
        modelBuilder.Entity<InboundMessage>().HasIndex(x => x.MessageKey).IsUnique();
        modelBuilder.Entity<NpsResponse>().HasOne(x => x.Survey).WithMany(s => s.Responses).HasForeignKey(x => x.SurveyId);
        modelBuilder.Entity<NpsResponse>().HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId);
        modelBuilder.Entity<NpsResponse>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<NpsResponse>().HasIndex(x => x.Token).IsUnique();
        modelBuilder.Entity<NpsSurvey>().HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById);

        // ---- SLA: chính sách áp cho khách hàng / hợp đồng / phiếu ----
        modelBuilder.Entity<Customer>().HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId);
        modelBuilder.Entity<Contract>().HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId);
        modelBuilder.Entity<Ticket>().HasOne(x => x.SlaPolicy).WithMany().HasForeignKey(x => x.SlaPolicyId);
        modelBuilder.Entity<Ticket>().HasIndex(x => x.SlaPausedAt);

        // ---- Form thu lead trên website ----
        modelBuilder.Entity<WebForm>().HasIndex(x => x.Token).IsUnique();
        modelBuilder.Entity<WebForm>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<WebForm>().HasOne(x => x.Campaign).WithMany().HasForeignKey(x => x.CampaignId);
        modelBuilder.Entity<WebForm>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        modelBuilder.Entity<Lead>().HasOne(x => x.WebForm).WithMany().HasForeignKey(x => x.WebFormId);

        modelBuilder.Entity<ReportAccess>().HasIndex(x => new { x.ReportKey, x.SubjectType, x.Subject }).IsUnique();
        modelBuilder.Entity<ReportSchedule>().HasIndex(x => new { x.IsActive, x.NextRunAt });
        modelBuilder.Entity<LoyaltyTransaction>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<LoyaltyTransaction>().HasIndex(x => new { x.CustomerId, x.CreatedAt });
        modelBuilder.Entity<LoyaltyTransaction>().HasIndex(x => x.PaymentId);
        modelBuilder.Entity<ApiKey>().HasIndex(x => x.KeyHash).IsUnique();
        modelBuilder.Entity<ApiKey>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<WebhookDelivery>().HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId);
        modelBuilder.Entity<WebhookDelivery>().HasIndex(x => new { x.Status, x.NextAttemptAt });
        modelBuilder.Entity<WebhookDelivery>().HasIndex(x => new { x.SubscriptionId, x.CreatedAt });
        modelBuilder.Entity<ConsentRecord>().HasIndex(x => new { x.SubjectType, x.SubjectId, x.Purpose });
        modelBuilder.Entity<ConsentRecord>().HasIndex(x => x.Email);
        modelBuilder.Entity<DataSubjectRequest>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<DataSubjectRequest>().HasIndex(x => new { x.Status, x.DueAt });
        modelBuilder.Entity<DataSubjectRequest>().HasOne(x => x.AssignedTo).WithMany().HasForeignKey(x => x.AssignedToId);
        modelBuilder.Entity<Contact>().HasOne(x => x.ReportsTo).WithMany().HasForeignKey(x => x.ReportsToId);
        modelBuilder.Entity<OpportunityContact>().HasOne(x => x.Opportunity).WithMany().HasForeignKey(x => x.OpportunityId);
        modelBuilder.Entity<OpportunityContact>().HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId);
        modelBuilder.Entity<OpportunityContact>().HasIndex(x => new { x.OpportunityId, x.ContactId }).IsUnique();
        modelBuilder.Entity<JourneyStep>().HasOne(x => x.Journey).WithMany(j => j.Steps).HasForeignKey(x => x.JourneyId);
        modelBuilder.Entity<JourneyStep>().HasIndex(x => new { x.JourneyId, x.Position });
        modelBuilder.Entity<JourneyEnrollment>().HasOne(x => x.Journey).WithMany().HasForeignKey(x => x.JourneyId);
        modelBuilder.Entity<JourneyEnrollment>().HasIndex(x => new { x.Status, x.NextRunAt });
        modelBuilder.Entity<JourneyEnrollment>().HasIndex(x => new { x.JourneyId, x.SubjectType, x.SubjectId });
        modelBuilder.Entity<JourneyLog>().HasIndex(x => new { x.JourneyId, x.StepId });
        modelBuilder.Entity<JourneyLog>().HasIndex(x => x.EnrollmentId);
        modelBuilder.Entity<UpsellAction>().HasIndex(x => new { x.CustomerId, x.ProductId });
        modelBuilder.Entity<DocumentTemplate>().HasIndex(x => new { x.DocType, x.IsActive });
        modelBuilder.Entity<ContractPaymentPlan>().HasOne(x => x.Contract).WithMany().HasForeignKey(x => x.ContractId);
        modelBuilder.Entity<ContractPaymentPlan>().HasIndex(x => x.ContractId).IsUnique();
        modelBuilder.Entity<PaymentScheduleItem>().HasOne(x => x.Plan).WithMany(p => p.Items).HasForeignKey(x => x.PlanId);
        modelBuilder.Entity<PaymentScheduleItem>().HasIndex(x => new { x.PlanId, x.Seq }).IsUnique();
        modelBuilder.Entity<PaymentScheduleItem>().HasIndex(x => x.ContractId);
        modelBuilder.Entity<PaymentScheduleItem>().HasIndex(x => x.InvoiceId);

        // ---- Khuyến mãi & voucher ----
        modelBuilder.Entity<Voucher>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Voucher>().HasOne(x => x.Promotion).WithMany().HasForeignKey(x => x.PromotionId);
        modelBuilder.Entity<Voucher>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<VoucherRedemption>().HasOne(x => x.Voucher).WithMany().HasForeignKey(x => x.VoucherId);
        modelBuilder.Entity<VoucherRedemption>().HasIndex(x => x.QuoteId);
        modelBuilder.Entity<VoucherRedemption>().HasIndex(x => x.InvoiceId);
        modelBuilder.Entity<VoucherRedemption>().HasIndex(x => x.CustomerId);
        modelBuilder.Entity<BankTransaction>().HasOne(x => x.Statement).WithMany(s => s.Transactions).HasForeignKey(x => x.StatementId);
        modelBuilder.Entity<BankTransaction>().HasIndex(x => x.Fingerprint).IsUnique();
        modelBuilder.Entity<BankTransaction>().HasIndex(x => x.Status);
        modelBuilder.Entity<BankTransaction>().HasIndex(x => x.PaymentId);
        modelBuilder.Entity<ApprovalRequest>().HasIndex(x => new { x.EntityType, x.EntityId });
        modelBuilder.Entity<ApprovalRequest>().HasIndex(x => x.Status);
        modelBuilder.Entity<ApprovalRequest>().HasOne(x => x.RequestedBy).WithMany().HasForeignKey(x => x.RequestedById);
        modelBuilder.Entity<ApprovalStep>().HasOne(x => x.Request).WithMany(r => r.Steps).HasForeignKey(x => x.RequestId);
        modelBuilder.Entity<ApprovalDelegation>().HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId);
        modelBuilder.Entity<ApprovalDelegation>().HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId);
        modelBuilder.Entity<QuoteResponse>().HasOne(x => x.Quote).WithMany().HasForeignKey(x => x.QuoteId);
        modelBuilder.Entity<ReferralReward>().HasIndex(x => x.ReferredId).IsUnique();
        modelBuilder.Entity<ReferralReward>().HasIndex(x => x.ReferrerId);
        modelBuilder.Entity<Customer>().HasIndex(x => x.ReferredById);
        modelBuilder.Entity<CustomerAsset>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<CustomerAsset>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<CustomerAsset>().HasIndex(x => x.InvoiceId);
        modelBuilder.Entity<CustomerAsset>().HasIndex(x => x.NextMaintenanceDate);
        modelBuilder.Entity<AssetVisit>().HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId);
        modelBuilder.Entity<CustomerAsset>().HasIndex(x => x.ServiceContractId);
        modelBuilder.Entity<Ticket>().HasIndex(x => x.AssetId);
        modelBuilder.Entity<Complaint>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Complaint>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<Complaint>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Complaint>().HasIndex(x => x.InvoiceId);
        modelBuilder.Entity<Complaint>().HasIndex(x => x.Status);
        modelBuilder.Entity<ComplaintLine>().HasOne(x => x.Complaint).WithMany(c => c.Lines).HasForeignKey(x => x.ComplaintId);
        modelBuilder.Entity<Refund>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Refund>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<Refund>().HasIndex(x => x.ComplaintId);
        modelBuilder.Entity<Expense>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Expense>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<Expense>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<Expense>().HasIndex(x => x.OpportunityId);
        modelBuilder.Entity<Expense>().HasIndex(x => x.Status);

        // Đối thủ cạnh tranh
        modelBuilder.Entity<Competitor>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<OpportunityCompetitor>().HasOne(x => x.Opportunity).WithMany().HasForeignKey(x => x.OpportunityId);
        modelBuilder.Entity<OpportunityCompetitor>().HasOne(x => x.Competitor).WithMany().HasForeignKey(x => x.CompetitorId);
        modelBuilder.Entity<OpportunityCompetitor>().HasIndex(x => new { x.OpportunityId, x.CompetitorId }).IsUnique();

        // Đơn hàng, giao hàng, kho
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<SalesOrder>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<SalesOrder>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<SalesOrder>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<SalesOrder>().HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        modelBuilder.Entity<SalesOrder>().HasIndex(x => x.QuoteId);
        modelBuilder.Entity<SalesOrder>().HasIndex(x => x.ContractId);
        modelBuilder.Entity<SalesOrder>().HasIndex(x => x.Status);
        modelBuilder.Entity<SalesOrderLine>().HasOne(x => x.SalesOrder).WithMany(x => x.Lines).HasForeignKey(x => x.SalesOrderId);
        modelBuilder.Entity<SalesOrderLine>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<Delivery>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Delivery>().HasOne(x => x.SalesOrder).WithMany().HasForeignKey(x => x.SalesOrderId);
        modelBuilder.Entity<Delivery>().HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        modelBuilder.Entity<Delivery>().HasIndex(x => x.Status);
        modelBuilder.Entity<DeliveryLine>().HasOne(x => x.Delivery).WithMany(x => x.Lines).HasForeignKey(x => x.DeliveryId);
        modelBuilder.Entity<DeliveryLine>().HasOne(x => x.SalesOrderLine).WithMany().HasForeignKey(x => x.SalesOrderLineId);
        modelBuilder.Entity<StockDocument>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<StockDocument>().HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        modelBuilder.Entity<StockDocument>().HasOne(x => x.ToWarehouse).WithMany().HasForeignKey(x => x.ToWarehouseId);
        modelBuilder.Entity<StockDocumentLine>().HasOne(x => x.StockDocument).WithMany(x => x.Lines).HasForeignKey(x => x.StockDocumentId);
        modelBuilder.Entity<StockDocumentLine>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<StockMovement>().HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        modelBuilder.Entity<StockMovement>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.ProductId, x.WarehouseId });
        modelBuilder.Entity<StockMovement>().HasIndex(x => x.DeliveryId);
        modelBuilder.Entity<StockMovement>().HasIndex(x => x.StockDocumentId);
        modelBuilder.Entity<Invoice>().HasIndex(x => x.SalesOrderId);
        modelBuilder.Entity<InvoiceLine>().HasIndex(x => x.SalesOrderLineId);

        // Mua hàng, hàng trả
        modelBuilder.Entity<Supplier>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<PurchaseOrder>().HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId);
        modelBuilder.Entity<PurchaseOrder>().HasOne(x => x.Warehouse).WithMany().HasForeignKey(x => x.WarehouseId);
        modelBuilder.Entity<PurchaseOrder>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => x.Status);
        modelBuilder.Entity<PurchaseOrderLine>().HasOne(x => x.PurchaseOrder).WithMany(x => x.Lines).HasForeignKey(x => x.PurchaseOrderId);
        modelBuilder.Entity<PurchaseOrderLine>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<SupplierPayment>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<SupplierPayment>().HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId);
        modelBuilder.Entity<SupplierPayment>().HasIndex(x => x.PurchaseOrderId);
        modelBuilder.Entity<StockDocument>().HasIndex(x => x.PurchaseOrderId);
        modelBuilder.Entity<StockDocument>().HasIndex(x => x.ComplaintId);
        modelBuilder.Entity<StockDocument>().HasIndex(x => x.SupplierId);
        modelBuilder.Entity<StockDocumentLine>().HasIndex(x => x.PurchaseOrderLineId);
        modelBuilder.Entity<StockDocumentLine>().HasIndex(x => x.ComplaintLineId);

        // ---- Hộp thư hợp nhất & định danh xuyên kênh ----
        modelBuilder.Entity<ChannelIdentity>().HasIndex(x => new { x.Channel, x.ExternalId }).IsUnique();
        modelBuilder.Entity<ChannelIdentity>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<ChannelIdentity>().HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId);
        modelBuilder.Entity<ChannelIdentity>().HasOne(x => x.Lead).WithMany().HasForeignKey(x => x.LeadId);
        modelBuilder.Entity<Conversation>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<Conversation>().HasIndex(x => new { x.Status, x.LastMessageAt });
        modelBuilder.Entity<Conversation>().HasOne(x => x.Identity).WithMany().HasForeignKey(x => x.IdentityId);
        modelBuilder.Entity<Conversation>().HasOne(x => x.AssignedTo).WithMany().HasForeignKey(x => x.AssignedToId);
        modelBuilder.Entity<Conversation>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        modelBuilder.Entity<Conversation>().HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId);
        modelBuilder.Entity<Conversation>().HasOne(x => x.Lead).WithMany().HasForeignKey(x => x.LeadId);
        modelBuilder.Entity<Conversation>().HasOne(x => x.Ticket).WithMany().HasForeignKey(x => x.TicketId);
        modelBuilder.Entity<ConversationMessage>().HasOne(x => x.Conversation).WithMany(c => c.Messages).HasForeignKey(x => x.ConversationId);
        modelBuilder.Entity<ConversationMessage>().HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);

        // ---- Kế hoạch bán hàng ----
        modelBuilder.Entity<SalesPlan>().HasIndex(x => x.Number).IsUnique();
        modelBuilder.Entity<SalesPlan>().HasIndex(x => new { x.Year, x.Status });
        modelBuilder.Entity<SalesPlan>().HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById);
        modelBuilder.Entity<SalesPlan>().HasOne(x => x.ApprovedBy).WithMany().HasForeignKey(x => x.ApprovedById);
        modelBuilder.Entity<SalesPlanMonth>().HasOne(x => x.SalesPlan).WithMany(p => p.Months).HasForeignKey(x => x.SalesPlanId);
        modelBuilder.Entity<SalesPlanMonth>().HasIndex(x => new { x.SalesPlanId, x.Month }).IsUnique();
        modelBuilder.Entity<SalesPlanProduct>().HasOne(x => x.SalesPlan).WithMany(p => p.Products).HasForeignKey(x => x.SalesPlanId);
        modelBuilder.Entity<SalesPlanMember>().HasOne(x => x.SalesPlan).WithMany(p => p.Members).HasForeignKey(x => x.SalesPlanId);
        modelBuilder.Entity<SalesPlanMember>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<SalesPlanMember>().HasIndex(x => new { x.SalesPlanId, x.UserId }).IsUnique();
        modelBuilder.Entity<SalesPlanAction>().HasOne(x => x.SalesPlan).WithMany(p => p.Actions).HasForeignKey(x => x.SalesPlanId);
        modelBuilder.Entity<SalesPlanAction>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);

        // ---- Cơ cấu chuỗi công ty / chi nhánh ----
        modelBuilder.Entity<Branch>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Branch>().HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId);
        modelBuilder.Entity<AppUser>().HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId);
        BranchScoped<Customer>(modelBuilder); BranchScoped<Contact>(modelBuilder); BranchScoped<Lead>(modelBuilder);
        BranchScoped<Opportunity>(modelBuilder); BranchScoped<Activity>(modelBuilder); BranchScoped<Quote>(modelBuilder);
        BranchScoped<BusinessPlan>(modelBuilder); BranchScoped<Contract>(modelBuilder); BranchScoped<Invoice>(modelBuilder);
        BranchScoped<Payment>(modelBuilder); BranchScoped<Campaign>(modelBuilder); BranchScoped<Ticket>(modelBuilder);
        BranchScoped<SalesPlan>(modelBuilder); BranchScoped<SalesOrder>(modelBuilder);

        // Không xóa dây chuyền: dữ liệu khách hàng phải xóa có chủ đích
        foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    /// <summary>Khóa ngoại tới đơn vị + bộ lọc toàn cục: chỉ thấy dữ liệu của các đơn vị trong phạm vi</summary>
    private void BranchScoped<T>(ModelBuilder mb) where T : class, IBranchScoped
    {
        mb.Entity<T>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId);
        mb.Entity<T>().HasQueryFilter(x => BranchFilterOff || BranchFilterIds.Contains(x.BranchId));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AssignBranchesAsync(CancellationToken.None).GetAwaiter().GetResult();
        SlaEngine.ApplyAsync(this).GetAwaiter().GetResult();
        var customerMoved = CustomerBranchChanged();
        var events = SuppressAudit ? null : AutomationService.Collect(this);
        var hooks = SuppressAudit ? null : WebhookEvents.Collect(this);
        var audit = SuppressAudit ? null : AuditTrail.Collect(this);
        var n = base.SaveChanges(acceptAllChangesOnSuccess);
        if (events is { Count: > 0 }) PendingEvents.AddRange(events);
        if (audit is { Count: > 0 }) { AuditLogs.AddRange(AuditTrail.Build(audit, Actor)); base.SaveChanges(acceptAllChangesOnSuccess); }
        if (hooks is { Count: > 0 } && WebhookEvents.Enqueue(this, hooks) > 0) base.SaveChanges(acceptAllChangesOnSuccess);
        if (customerMoved) SyncTicketBranchesAsync().GetAwaiter().GetResult();
        return n;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        await AssignBranchesAsync(ct);
        await SlaEngine.ApplyAsync(this, ct);
        var customerMoved = CustomerBranchChanged();
        // Nhật ký: thu thập trước khi lưu (giá trị cũ), ghi sau khi lưu (đã có Id của bản ghi mới)
        var events = SuppressAudit ? null : AutomationService.Collect(this);
        var hooks = SuppressAudit ? null : WebhookEvents.Collect(this);
        var audit = SuppressAudit ? null : AuditTrail.Collect(this);
        var n = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        if (events is { Count: > 0 }) PendingEvents.AddRange(events);
        if (audit is { Count: > 0 }) { AuditLogs.AddRange(AuditTrail.Build(audit, Actor)); await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct); }
        if (hooks is { Count: > 0 } && WebhookEvents.Enqueue(this, hooks) > 0) await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        if (customerMoved) await SyncTicketBranchesAsync(ct);
        return n;
    }

    private bool CustomerBranchChanged() =>
        ChangeTracker.Entries<Customer>().Any(e => e.State == EntityState.Modified && e.Property(x => x.BranchId).IsModified);

    /// <summary>Phiếu hỗ trợ đi theo đơn vị của khách hàng (sau khi khách hàng chuyển đơn vị)</summary>
    public Task<int> SyncTicketBranchesAsync(CancellationToken ct = default) =>
        Database.ExecuteSqlRawAsync("UPDATE t SET t.[BranchId] = c.[BranchId] FROM [dbo].[Tickets] t JOIN [dbo].[Customers] c ON c.[Id] = t.[CustomerId] WHERE t.[BranchId] <> c.[BranchId]", ct);

    /// <summary>
    /// Gán đơn vị cho bản ghi nghiệp vụ: theo đơn vị của người phụ trách (cả khi đổi người phụ trách);
    /// phiếu hỗ trợ: theo khách hàng; không có người phụ trách → theo khách hàng → theo đơn vị đang làm việc của người dùng → đơn vị gốc.
    /// </summary>
    /// <summary>Phiếu hỗ trợ thuộc đơn vị của khách hàng (tổng đài CSKH xử lý cho cả chuỗi), không theo người xử lý</summary>
    private static bool FollowsCustomer(object entity) => entity is Ticket;

    private async Task AssignBranchesAsync(CancellationToken ct)
    {
        var entries = ChangeTracker.Entries<IBranchScoped>()
            .Where(e => e.State == EntityState.Added
                     || e.State == EntityState.Modified && (FollowsCustomer(e.Entity)
                         ? e.Property("CustomerId").IsModified
                         : e.Entity is IOwned && e.Property(nameof(IOwned.OwnerId)).IsModified))
            .ToList();
        if (entries.Count == 0) return;

        var ownerIds = entries.Select(e => (e.Entity as IOwned)?.OwnerId).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var ownerBranch = ownerIds.Count == 0 ? new Dictionary<int, int>()
            : await Users.Where(u => ownerIds.Contains(u.Id)).Select(u => new { u.Id, u.BranchId }).ToDictionaryAsync(x => x.Id, x => x.BranchId, ct);
        int? root = null;
        foreach (var e in entries)
        {
            var byCustomer = FollowsCustomer(e.Entity);
            var owner = (e.Entity as IOwned)?.OwnerId;
            if (!byCustomer && owner.HasValue && ownerBranch.TryGetValue(owner.Value, out var ob) && ob != 0) { e.Entity.BranchId = ob; continue; }
            if (!byCustomer && e.State != EntityState.Added) continue;   // bỏ người phụ trách: giữ đơn vị cũ
            var custProp = e.Metadata.FindProperty("CustomerId");
            if (custProp != null && e.Property("CustomerId").CurrentValue is int cid && cid > 0)
            {
                var cb = Customers.Local.FirstOrDefault(c => c.Id == cid)?.BranchId
                         ?? await Customers.IgnoreQueryFilters().Where(c => c.Id == cid).Select(c => (int?)c.BranchId).FirstOrDefaultAsync(ct);
                if (cb is > 0) { e.Entity.BranchId = cb.Value; continue; }
            }
            if (e.State != EntityState.Added) continue;
            if (e.Entity.BranchId > 0 && await Branches.AnyAsync(b => b.Id == e.Entity.BranchId, ct)) continue;   // đã chỉ định sẵn (không người phụ trách / khách hàng)
            if (_scope?.WorkingBranchId is int wb && wb > 0) { e.Entity.BranchId = wb; continue; }
            root ??= await Branches.Where(b => b.ParentId == null).OrderBy(b => b.Id).Select(b => (int?)b.Id).FirstOrDefaultAsync(ct) ?? 0;
            e.Entity.BranchId = root.Value;
        }
    }
}
