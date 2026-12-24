using Microsoft.EntityFrameworkCore;

namespace CRM.Web.Data;

/// <summary>
/// Bổ sung các bảng mới cho database đã được tạo trước đó bằng EnsureCreated (EnsureCreated không thêm bảng
/// vào DB đã tồn tại). Mỗi bước kiểm tra tồn tại trước nên chạy lại nhiều lần an toàn.
/// Cấu trúc phải khớp với model EF trong CrmDbContext / Entities.
/// </summary>
public static class SchemaUpgrader
{
    public static async Task EnsureAsync(CrmDbContext db)
    {
        foreach (var sql in Steps) await db.Database.ExecuteSqlRawAsync(sql);
        foreach (var sql in BranchSteps()) await db.Database.ExecuteSqlRawAsync(sql);
        await EnsureCatalogCodesAsync(db);
        await ReportingSchema.EnsureAsync(db);
        await Infrastructure.PlatformDefaults.EnsureAsync(db);
    }

    private sealed class CatalogCodeRow
    {
        public int Id { get; set; }
        public int Group { get; set; }
        public string Name { get; set; } = "";
        public string? Code { get; set; }
    }

    /// <summary>
    /// Cột Mã cho danh mục: thêm cột (nếu chưa có), tự cấp mã từ tên cho các mục chưa có mã,
    /// rồi đặt NOT NULL + duy nhất theo (Group, Code).
    /// </summary>
    private static async Task EnsureCatalogCodesAsync(CrmDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            IF COL_LENGTH(N'dbo.CatalogItems', N'Code') IS NULL
                ALTER TABLE [dbo].[CatalogItems] ADD [Code] nvarchar(30) NULL;
            """);

        var rows = await db.Database.SqlQueryRaw<CatalogCodeRow>(
            "SELECT [Id], [Group], [Name], [Code] FROM [dbo].[CatalogItems] ORDER BY [Group], [SortOrder], [Id]").ToListAsync();
        foreach (var grp in rows.GroupBy(r => r.Group))
        {
            var used = grp.Where(r => !string.IsNullOrWhiteSpace(r.Code)).Select(r => r.Code!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var r in grp.Where(r => string.IsNullOrWhiteSpace(r.Code)))
            {
                var code = Infrastructure.CatalogCode.Suggest(r.Name, used);
                used.Add(code);
                await db.Database.ExecuteSqlRawAsync("UPDATE [dbo].[CatalogItems] SET [Code] = {0} WHERE [Id] = {1}", code, r.Id);
            }
        }

        await db.Database.ExecuteSqlRawAsync("""
            IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.CatalogItems') AND name = N'Code' AND is_nullable = 1)
                ALTER TABLE [dbo].[CatalogItems] ALTER COLUMN [Code] nvarchar(30) NOT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.CatalogItems') AND name = N'IX_CatalogItems_Group_Code')
                CREATE UNIQUE INDEX [IX_CatalogItems_Group_Code] ON [dbo].[CatalogItems] ([Group], [Code]);
            """);
    }

    /// <summary>Bảng đơn vị cho tất cả các bảng thuộc đơn vị (người dùng + nghiệp vụ)</summary>
    public static readonly string[] BranchScopedTables =
        { "Users", "Customers", "Contacts", "Leads", "Opportunities", "Activities", "Quotes", "BusinessPlans", "Contracts", "Invoices", "Payments", "Campaigns", "Tickets" };

    /// <summary>
    /// Chuỗi công ty / chi nhánh: bảng Branches + đơn vị gốc; thêm BranchId (NOT NULL, mặc định = đơn vị gốc cho dữ liệu cũ)
    /// vào người dùng và các bảng nghiệp vụ.
    /// </summary>
    private static IEnumerable<string> BranchSteps()
    {
        yield return """
            IF OBJECT_ID(N'[dbo].[AppSettings]', N'U') IS NULL
                CREATE TABLE [dbo].[AppSettings] (
                    [Key] nvarchar(100) NOT NULL CONSTRAINT [PK_AppSettings] PRIMARY KEY,
                    [Value] nvarchar(max) NULL,
                    [UpdatedAt] datetime2 NOT NULL
                );
            IF COL_LENGTH(N'dbo.Users', N'UiPrefs') IS NULL
                ALTER TABLE [dbo].[Users] ADD [UiPrefs] nvarchar(1000) NULL;
            """;
        // Việc chính của phiếu hỗ trợ lỡ ghi tiêu đề tiếng Anh (tạo ngoài request trên máy cài tiếng Anh) → tiếng Việt
        yield return "IF COL_LENGTH(N'dbo.Activities', N'IsTicketMain') IS NOT NULL EXEC(N'UPDATE [dbo].[Activities] SET [Subject] = N''Xử lý phiếu '' + SUBSTRING([Subject], 15, 200) WHERE [IsTicketMain] = 1 AND [Subject] LIKE N''Handle ticket %''')";
        // ---------- Quản lý công việc + thông báo ----------
        yield return """
            IF COL_LENGTH(N'dbo.Activities', N'AssignedById') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Activities] ADD
                    [AssignedById] int NULL CONSTRAINT [FK_Activities_Users_AssignedById] REFERENCES [dbo].[Users] ([Id]),
                    [StartedAt] datetime2 NULL,
                    [Progress] int NOT NULL CONSTRAINT [DF_Activities_Progress] DEFAULT 0;
                EXEC(N'CREATE INDEX [IX_Activities_AssignedById] ON [dbo].[Activities] ([AssignedById])');
            END
            """;
        yield return """
            IF OBJECT_ID(N'[dbo].[TaskChecklistItems]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[TaskChecklistItems] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TaskChecklistItems] PRIMARY KEY,
                    [ActivityId] int NOT NULL CONSTRAINT [FK_TaskChecklistItems_Activities_ActivityId] REFERENCES [dbo].[Activities] ([Id]),
                    [Title] nvarchar(300) NOT NULL,
                    [IsDone] bit NOT NULL,
                    [DoneAt] datetime2 NULL,
                    [SortOrder] int NOT NULL
                );
                CREATE INDEX [IX_TaskChecklistItems_ActivityId] ON [dbo].[TaskChecklistItems] ([ActivityId]);
            END
            IF OBJECT_ID(N'[dbo].[TaskComments]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[TaskComments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TaskComments] PRIMARY KEY,
                    [ActivityId] int NOT NULL CONSTRAINT [FK_TaskComments_Activities_ActivityId] REFERENCES [dbo].[Activities] ([Id]),
                    [Body] nvarchar(2000) NOT NULL,
                    [IsSystem] bit NOT NULL,
                    [AuthorId] int NULL CONSTRAINT [FK_TaskComments_Users_AuthorId] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_TaskComments_ActivityId] ON [dbo].[TaskComments] ([ActivityId]);
                CREATE INDEX [IX_TaskComments_AuthorId] ON [dbo].[TaskComments] ([AuthorId]);
            END
            IF OBJECT_ID(N'[dbo].[Notifications]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Notifications] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Notifications] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_Notifications_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                    [Type] nvarchar(30) NOT NULL,
                    [Title] nvarchar(300) NOT NULL,
                    [Body] nvarchar(500) NULL,
                    [Url] nvarchar(300) NULL,
                    [Key] nvarchar(150) NULL,
                    [ActorId] int NULL CONSTRAINT [FK_Notifications_Users_ActorId] REFERENCES [dbo].[Users] ([Id]),
                    [IsRead] bit NOT NULL,
                    [ReadAt] datetime2 NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_Notifications_UserId_IsRead_CreatedAt] ON [dbo].[Notifications] ([UserId], [IsRead], [CreatedAt]);
                CREATE INDEX [IX_Notifications_UserId_Key] ON [dbo].[Notifications] ([UserId], [Key]);
                CREATE INDEX [IX_Notifications_ActorId] ON [dbo].[Notifications] ([ActorId]);
            END
            """;
        yield return """
            IF OBJECT_ID(N'[dbo].[Branches]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Branches] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Branches] PRIMARY KEY,
                    [Code] nvarchar(20) NOT NULL,
                    [Name] nvarchar(200) NOT NULL,
                    [ShortName] nvarchar(100) NULL,
                    [Type] int NOT NULL,
                    [ParentId] int NULL CONSTRAINT [FK_Branches_Branches_ParentId] REFERENCES [dbo].[Branches] ([Id]),
                    [TaxCode] nvarchar(20) NULL,
                    [Address] nvarchar(300) NULL,
                    [Phone] nvarchar(50) NULL,
                    [Email] nvarchar(150) NULL,
                    [Representative] nvarchar(150) NULL,
                    [BankAccount] nvarchar(200) NULL,
                    [InvoiceSymbol] nvarchar(20) NULL,
                    [SortOrder] int NOT NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Branches_Code] ON [dbo].[Branches] ([Code]);
                CREATE INDEX [IX_Branches_ParentId] ON [dbo].[Branches] ([ParentId]);
            END
            IF NOT EXISTS (SELECT 1 FROM [dbo].[Branches])
                INSERT INTO [dbo].[Branches] ([Code], [Name], [Type], [SortOrder], [IsActive], [CreatedAt])
                VALUES (N'HQ', N'Công ty chính', 1, 0, 1, SYSDATETIME());
            """;
        foreach (var t in BranchScopedTables)
            yield return $"""
                IF COL_LENGTH(N'dbo.{t}', N'BranchId') IS NULL
                BEGIN
                    DECLARE @root nvarchar(12) = CAST((SELECT MIN([Id]) FROM [dbo].[Branches] WHERE [ParentId] IS NULL) AS nvarchar(12));
                    DECLARE @sql nvarchar(max) = N'ALTER TABLE [dbo].[{t}] ADD [BranchId] int NOT NULL CONSTRAINT [DF_{t}_BranchId] DEFAULT ' + @root
                        + N' CONSTRAINT [FK_{t}_Branches_BranchId] REFERENCES [dbo].[Branches] ([Id])';
                    EXEC(@sql);
                    EXEC(N'CREATE INDEX [IX_{t}_BranchId] ON [dbo].[{t}] ([BranchId])');
                END
                """;
        // ---------- Nền tảng: nhật ký, bảo mật đăng nhập, email, phân quyền, chia sẻ ----------
        yield return """
            IF COL_LENGTH(N'dbo.Users', N'FailedLoginCount') IS NULL
                ALTER TABLE [dbo].[Users] ADD
                    [FailedLoginCount] int NOT NULL CONSTRAINT [DF_Users_FailedLoginCount] DEFAULT 0,
                    [LockoutUntil] datetime2 NULL,
                    [TwoFactorEnabled] bit NOT NULL CONSTRAINT [DF_Users_TwoFactorEnabled] DEFAULT 0,
                    [TwoFactorSecret] nvarchar(500) NULL,
                    [PasswordChangedAt] datetime2 NULL,
                    [EmailNotifications] bit NOT NULL CONSTRAINT [DF_Users_EmailNotifications] DEFAULT 0;
            IF OBJECT_ID(N'[dbo].[AuditLogs]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[AuditLogs] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AuditLogs] PRIMARY KEY,
                    [EntityType] nvarchar(50) NOT NULL,
                    [EntityId] int NOT NULL,
                    [Action] nvarchar(20) NOT NULL,
                    [Title] nvarchar(300) NULL,
                    [Changes] nvarchar(max) NULL,
                    [UserId] int NULL,
                    [UserName] nvarchar(150) NULL,
                    [Ip] nvarchar(50) NULL,
                    [At] datetime2 NOT NULL
                );
                CREATE INDEX [IX_AuditLogs_EntityType_EntityId] ON [dbo].[AuditLogs] ([EntityType], [EntityId]);
                CREATE INDEX [IX_AuditLogs_At] ON [dbo].[AuditLogs] ([At]);
            END
            IF OBJECT_ID(N'[dbo].[LoginLogs]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[LoginLogs] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_LoginLogs] PRIMARY KEY,
                    [UserId] int NULL,
                    [Username] nvarchar(50) NOT NULL,
                    [Success] bit NOT NULL,
                    [Reason] nvarchar(100) NULL,
                    [Ip] nvarchar(50) NULL,
                    [UserAgent] nvarchar(300) NULL,
                    [At] datetime2 NOT NULL
                );
                CREATE INDEX [IX_LoginLogs_At] ON [dbo].[LoginLogs] ([At]);
                CREATE INDEX [IX_LoginLogs_UserId] ON [dbo].[LoginLogs] ([UserId]);
            END
            IF OBJECT_ID(N'[dbo].[PasswordResetTokens]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[PasswordResetTokens] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PasswordResetTokens] PRIMARY KEY,
                    [UserId] int NOT NULL CONSTRAINT [FK_PasswordResetTokens_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                    [TokenHash] nvarchar(100) NOT NULL,
                    [ExpiresAt] datetime2 NOT NULL,
                    [UsedAt] datetime2 NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_PasswordResetTokens_TokenHash] ON [dbo].[PasswordResetTokens] ([TokenHash]);
                CREATE INDEX [IX_PasswordResetTokens_UserId] ON [dbo].[PasswordResetTokens] ([UserId]);
            END
            IF OBJECT_ID(N'[dbo].[EmailMessages]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[EmailMessages] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EmailMessages] PRIMARY KEY,
                    [To] nvarchar(500) NOT NULL,
                    [Cc] nvarchar(500) NULL,
                    [Subject] nvarchar(300) NOT NULL,
                    [Body] nvarchar(max) NOT NULL,
                    [Status] int NOT NULL,
                    [Attempts] int NOT NULL,
                    [Error] nvarchar(1000) NULL,
                    [AttachmentIds] nvarchar(500) NULL,
                    [RelatedType] nvarchar(30) NULL,
                    [RelatedId] int NULL,
                    [CustomerId] int NULL,
                    [CampaignMemberId] int NULL,
                    [CreatedById] int NULL CONSTRAINT [FK_EmailMessages_Users_CreatedById] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedAt] datetime2 NOT NULL,
                    [SentAt] datetime2 NULL
                );
                CREATE INDEX [IX_EmailMessages_Status_CreatedAt] ON [dbo].[EmailMessages] ([Status], [CreatedAt]);
                CREATE INDEX [IX_EmailMessages_RelatedType_RelatedId] ON [dbo].[EmailMessages] ([RelatedType], [RelatedId]);
                CREATE INDEX [IX_EmailMessages_CustomerId] ON [dbo].[EmailMessages] ([CustomerId]);
                CREATE INDEX [IX_EmailMessages_CreatedById] ON [dbo].[EmailMessages] ([CreatedById]);
            END
            IF OBJECT_ID(N'[dbo].[EmailTemplates]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[EmailTemplates] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EmailTemplates] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [Code] nvarchar(50) NULL,
                    [Scope] nvarchar(30) NULL,
                    [Subject] nvarchar(300) NOT NULL,
                    [Body] nvarchar(max) NOT NULL,
                    [IsActive] bit NOT NULL,
                    [UpdatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_EmailTemplates_Code] ON [dbo].[EmailTemplates] ([Code]);
            END
            IF OBJECT_ID(N'[dbo].[RolePermissions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[RolePermissions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_RolePermissions] PRIMARY KEY,
                    [Role] nvarchar(20) NOT NULL,
                    [Permission] nvarchar(60) NOT NULL,
                    [Allowed] bit NOT NULL
                );
                CREATE UNIQUE INDEX [IX_RolePermissions_Role_Permission] ON [dbo].[RolePermissions] ([Role], [Permission]);
            END
            IF OBJECT_ID(N'[dbo].[RecordShares]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[RecordShares] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_RecordShares] PRIMARY KEY,
                    [EntityType] nvarchar(30) NOT NULL,
                    [EntityId] int NOT NULL,
                    [UserId] int NOT NULL CONSTRAINT [FK_RecordShares_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                    [CanEdit] bit NOT NULL,
                    [SharedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_RecordShares_EntityType_EntityId_UserId] ON [dbo].[RecordShares] ([EntityType], [EntityId], [UserId]);
                CREATE INDEX [IX_RecordShares_UserId] ON [dbo].[RecordShares] ([UserId]);
            END
            """;

        // ---------- Vận hành bán hàng: tự động hoá, bảng giá, nhãn, trường tùy biến, định kỳ ----------
        yield return """
            IF COL_LENGTH(N'dbo.Leads', N'Score') IS NULL
                ALTER TABLE [dbo].[Leads] ADD [Score] int NOT NULL CONSTRAINT [DF_Leads_Score] DEFAULT 0;
            IF COL_LENGTH(N'dbo.Quotes', N'ApprovalStatus') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Quotes] ADD
                    [ApprovalStatus] int NOT NULL CONSTRAINT [DF_Quotes_ApprovalStatus] DEFAULT 0,
                    [EffectiveDiscount] decimal(5,2) NOT NULL CONSTRAINT [DF_Quotes_EffectiveDiscount] DEFAULT 0,
                    [DiscountApprovedById] int NULL CONSTRAINT [FK_Quotes_Users_DiscountApprovedById] REFERENCES [dbo].[Users] ([Id]),
                    [DiscountApprovedAt] datetime2 NULL,
                    [ApprovalNote] nvarchar(500) NULL;
                EXEC(N'CREATE INDEX [IX_Quotes_DiscountApprovedById] ON [dbo].[Quotes] ([DiscountApprovedById])');
            END
            IF COL_LENGTH(N'dbo.Contracts', N'BillingCycle') IS NULL
                ALTER TABLE [dbo].[Contracts] ADD
                    [BillingCycle] int NOT NULL CONSTRAINT [DF_Contracts_BillingCycle] DEFAULT 0,
                    [RecurringAmount] decimal(18,0) NOT NULL CONSTRAINT [DF_Contracts_RecurringAmount] DEFAULT 0,
                    [NextBillingDate] datetime2 NULL,
                    [RenewalNoticeDays] int NOT NULL CONSTRAINT [DF_Contracts_RenewalNoticeDays] DEFAULT 60,
                    [RenewalOpportunityId] int NULL,
                    [RenewedFromId] int NULL;
            IF OBJECT_ID(N'[dbo].[PriceLists]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[PriceLists] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PriceLists] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [ValidFrom] datetime2 NULL,
                    [ValidTo] datetime2 NULL,
                    [IsActive] bit NOT NULL,
                    [UpdatedAt] datetime2 NOT NULL
                );
                CREATE TABLE [dbo].[PriceListItems] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PriceListItems] PRIMARY KEY,
                    [PriceListId] int NOT NULL CONSTRAINT [FK_PriceListItems_PriceLists_PriceListId] REFERENCES [dbo].[PriceLists] ([Id]),
                    [ProductId] int NOT NULL CONSTRAINT [FK_PriceListItems_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Price] decimal(18,0) NOT NULL
                );
                CREATE UNIQUE INDEX [IX_PriceListItems_PriceListId_ProductId] ON [dbo].[PriceListItems] ([PriceListId], [ProductId]);
                CREATE INDEX [IX_PriceListItems_ProductId] ON [dbo].[PriceListItems] ([ProductId]);
            END
            IF COL_LENGTH(N'dbo.Customers', N'PriceListId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Customers] ADD [PriceListId] int NULL CONSTRAINT [FK_Customers_PriceLists_PriceListId] REFERENCES [dbo].[PriceLists] ([Id]);
                EXEC(N'CREATE INDEX [IX_Customers_PriceListId] ON [dbo].[Customers] ([PriceListId])');
            END
            IF OBJECT_ID(N'[dbo].[AutomationRules]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[AutomationRules] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AutomationRules] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [IsActive] bit NOT NULL,
                    [Trigger] int NOT NULL,
                    [Days] int NULL,
                    [Condition] int NULL,
                    [Action] int NOT NULL,
                    [Assignee] int NOT NULL,
                    [AssigneeUserId] int NULL CONSTRAINT [FK_AutomationRules_Users_AssigneeUserId] REFERENCES [dbo].[Users] ([Id]),
                    [Title] nvarchar(200) NULL,
                    [Message] nvarchar(1000) NULL,
                    [TaskDueDays] int NOT NULL,
                    [TaskPriority] int NOT NULL,
                    [EmailTemplateId] int NULL,
                    [RunCount] int NOT NULL,
                    [LastRunAt] datetime2 NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_AutomationRules_AssigneeUserId] ON [dbo].[AutomationRules] ([AssigneeUserId]);
                CREATE INDEX [IX_AutomationRules_Trigger_IsActive] ON [dbo].[AutomationRules] ([Trigger], [IsActive]);
                CREATE TABLE [dbo].[AutomationLogs] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AutomationLogs] PRIMARY KEY,
                    [RuleId] int NOT NULL,
                    [EntityType] nvarchar(30) NOT NULL,
                    [EntityId] int NOT NULL,
                    [Key] nvarchar(60) NOT NULL,
                    [Result] nvarchar(300) NULL,
                    [At] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_AutomationLogs_RuleId_EntityType_EntityId_Key] ON [dbo].[AutomationLogs] ([RuleId], [EntityType], [EntityId], [Key]);
            END
            IF OBJECT_ID(N'[dbo].[Tags]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Tags] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Tags] PRIMARY KEY,
                    [Name] nvarchar(50) NOT NULL,
                    [Color] nvarchar(7) NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Tags_Name] ON [dbo].[Tags] ([Name]);
                CREATE TABLE [dbo].[EntityTags] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_EntityTags] PRIMARY KEY,
                    [TagId] int NOT NULL CONSTRAINT [FK_EntityTags_Tags_TagId] REFERENCES [dbo].[Tags] ([Id]),
                    [EntityType] nvarchar(30) NOT NULL,
                    [EntityId] int NOT NULL
                );
                CREATE UNIQUE INDEX [IX_EntityTags_TagId_EntityType_EntityId] ON [dbo].[EntityTags] ([TagId], [EntityType], [EntityId]);
                CREATE INDEX [IX_EntityTags_EntityType_EntityId] ON [dbo].[EntityTags] ([EntityType], [EntityId]);
            END
            IF OBJECT_ID(N'[dbo].[CustomFieldDefs]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[CustomFieldDefs] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CustomFieldDefs] PRIMARY KEY,
                    [EntityType] nvarchar(30) NOT NULL,
                    [Label] nvarchar(100) NOT NULL,
                    [Type] int NOT NULL,
                    [Options] nvarchar(2000) NULL,
                    [Required] bit NOT NULL,
                    [ShowInList] bit NOT NULL,
                    [SortOrder] int NOT NULL,
                    [IsActive] bit NOT NULL
                );
                CREATE INDEX [IX_CustomFieldDefs_EntityType] ON [dbo].[CustomFieldDefs] ([EntityType]);
                CREATE TABLE [dbo].[CustomFieldValues] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CustomFieldValues] PRIMARY KEY,
                    [FieldId] int NOT NULL CONSTRAINT [FK_CustomFieldValues_CustomFieldDefs_FieldId] REFERENCES [dbo].[CustomFieldDefs] ([Id]),
                    [EntityId] int NOT NULL,
                    [Value] nvarchar(1000) NULL
                );
                CREATE UNIQUE INDEX [IX_CustomFieldValues_FieldId_EntityId] ON [dbo].[CustomFieldValues] ([FieldId], [EntityId]);
            END
            """;

        // ---------- Chăm sóc khách hàng nâng cao: kho kiến thức, email → phiếu, cổng khách hàng, NPS ----------
        yield return """
            IF COL_LENGTH(N'dbo.Contacts', N'PortalEnabled') IS NULL
                ALTER TABLE [dbo].[Contacts] ADD
                    [PortalEnabled] bit NOT NULL CONSTRAINT [DF_Contacts_PortalEnabled] DEFAULT 0,
                    [PortalPasswordHash] nvarchar(500) NULL,
                    [PortalLastLoginAt] datetime2 NULL;
            IF COL_LENGTH(N'dbo.Tickets', N'ReporterEmail') IS NULL
                ALTER TABLE [dbo].[Tickets] ADD [ReporterEmail] nvarchar(150) NULL;
            IF COL_LENGTH(N'dbo.TicketComments', N'FromCustomer') IS NULL
                ALTER TABLE [dbo].[TicketComments] ADD
                    [FromCustomer] bit NOT NULL CONSTRAINT [DF_TicketComments_FromCustomer] DEFAULT 0,
                    [AuthorName] nvarchar(150) NULL;
            IF OBJECT_ID(N'[dbo].[KbArticles]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[KbArticles] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_KbArticles] PRIMARY KEY,
                    [Title] nvarchar(200) NOT NULL,
                    [Category] nvarchar(100) NULL,
                    [Body] nvarchar(max) NOT NULL,
                    [Keywords] nvarchar(300) NULL,
                    [IsPublic] bit NOT NULL,
                    [IsTemplate] bit NOT NULL,
                    [IsActive] bit NOT NULL,
                    [Views] int NOT NULL,
                    [Helpful] int NOT NULL,
                    [NotHelpful] int NOT NULL,
                    [AuthorId] int NULL CONSTRAINT [FK_KbArticles_Users_AuthorId] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_KbArticles_AuthorId] ON [dbo].[KbArticles] ([AuthorId]);
                CREATE INDEX [IX_KbArticles_Category] ON [dbo].[KbArticles] ([Category]);
            END
            IF OBJECT_ID(N'[dbo].[InboundMessages]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[InboundMessages] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_InboundMessages] PRIMARY KEY,
                    [MessageKey] nvarchar(300) NOT NULL,
                    [From] nvarchar(200) NULL,
                    [Subject] nvarchar(300) NULL,
                    [TicketId] int NULL,
                    [Result] nvarchar(20) NULL,
                    [ReceivedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_InboundMessages_MessageKey] ON [dbo].[InboundMessages] ([MessageKey]);
            END
            IF OBJECT_ID(N'[dbo].[NpsSurveys]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[NpsSurveys] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_NpsSurveys] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [Question] nvarchar(300) NOT NULL,
                    [Status] int NOT NULL,
                    [CreatedById] int NULL CONSTRAINT [FK_NpsSurveys_Users_CreatedById] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedAt] datetime2 NOT NULL,
                    [SentAt] datetime2 NULL
                );
                CREATE INDEX [IX_NpsSurveys_CreatedById] ON [dbo].[NpsSurveys] ([CreatedById]);
                CREATE TABLE [dbo].[NpsResponses] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_NpsResponses] PRIMARY KEY,
                    [SurveyId] int NOT NULL CONSTRAINT [FK_NpsResponses_NpsSurveys_SurveyId] REFERENCES [dbo].[NpsSurveys] ([Id]),
                    [ContactId] int NULL CONSTRAINT [FK_NpsResponses_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                    [CustomerId] int NULL CONSTRAINT [FK_NpsResponses_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [Email] nvarchar(150) NOT NULL,
                    [Token] nvarchar(64) NOT NULL,
                    [Score] int NULL,
                    [Comment] nvarchar(2000) NULL,
                    [SentAt] datetime2 NULL,
                    [RespondedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_NpsResponses_Token] ON [dbo].[NpsResponses] ([Token]);
                CREATE INDEX [IX_NpsResponses_SurveyId] ON [dbo].[NpsResponses] ([SurveyId]);
                CREATE INDEX [IX_NpsResponses_ContactId] ON [dbo].[NpsResponses] ([ContactId]);
                CREATE INDEX [IX_NpsResponses_CustomerId] ON [dbo].[NpsResponses] ([CustomerId]);
            END
            """;

        // ---------- SLA: chính sách theo khách hàng / hợp đồng, giờ làm việc, dừng khi chờ khách ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[SlaPolicies]', N'U') IS NULL
                CREATE TABLE [dbo].[SlaPolicies] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SlaPolicies] PRIMARY KEY,
                    [Name] nvarchar(100) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [IsDefault] bit NOT NULL,
                    [IsActive] bit NOT NULL,
                    [BusinessHours] bit NOT NULL,
                    [PauseWhenWaiting] bit NOT NULL,
                    [Escalate] bit NOT NULL,
                    [UrgentResponse] decimal(6,2) NOT NULL,
                    [UrgentResolve] decimal(6,2) NOT NULL,
                    [HighResponse] decimal(6,2) NOT NULL,
                    [HighResolve] decimal(6,2) NOT NULL,
                    [NormalResponse] decimal(6,2) NOT NULL,
                    [NormalResolve] decimal(6,2) NOT NULL,
                    [LowResponse] decimal(6,2) NOT NULL,
                    [LowResolve] decimal(6,2) NOT NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
            IF COL_LENGTH(N'dbo.Customers', N'SlaPolicyId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Customers] ADD [SlaPolicyId] int NULL CONSTRAINT [FK_Customers_SlaPolicies_SlaPolicyId] REFERENCES [dbo].[SlaPolicies] ([Id]);
                EXEC(N'CREATE INDEX [IX_Customers_SlaPolicyId] ON [dbo].[Customers] ([SlaPolicyId])');
            END
            IF COL_LENGTH(N'dbo.Contracts', N'SlaPolicyId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Contracts] ADD [SlaPolicyId] int NULL CONSTRAINT [FK_Contracts_SlaPolicies_SlaPolicyId] REFERENCES [dbo].[SlaPolicies] ([Id]);
                EXEC(N'CREATE INDEX [IX_Contracts_SlaPolicyId] ON [dbo].[Contracts] ([SlaPolicyId])');
            END
            IF COL_LENGTH(N'dbo.Tickets', N'SlaPolicyId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Tickets] ADD
                    [SlaPolicyId] int NULL CONSTRAINT [FK_Tickets_SlaPolicies_SlaPolicyId] REFERENCES [dbo].[SlaPolicies] ([Id]),
                    [SlaPausedAt] datetime2 NULL,
                    [SlaPausedMinutes] int NOT NULL CONSTRAINT [DF_Tickets_SlaPausedMinutes] DEFAULT 0;
                EXEC(N'CREATE INDEX [IX_Tickets_SlaPolicyId] ON [dbo].[Tickets] ([SlaPolicyId])');
                EXEC(N'CREATE INDEX [IX_Tickets_SlaPausedAt] ON [dbo].[Tickets] ([SlaPausedAt])');
            END
            """;

        // ---------- Form thu lead trên website (UTM, đồng ý xử lý dữ liệu) ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[WebForms]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[WebForms] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_WebForms] PRIMARY KEY,
                    [Name] nvarchar(100) NOT NULL,
                    [Token] nvarchar(32) NOT NULL,
                    [IsActive] bit NOT NULL,
                    [Title] nvarchar(150) NULL,
                    [Intro] nvarchar(500) NULL,
                    [SubmitText] nvarchar(50) NULL,
                    [SuccessMessage] nvarchar(500) NULL,
                    [RedirectUrl] nvarchar(300) NULL,
                    [Accent] nvarchar(7) NULL,
                    [AskCompany] bit NOT NULL,
                    [AskJobTitle] bit NOT NULL,
                    [AskMessage] bit NOT NULL,
                    [RequireEmail] bit NOT NULL,
                    [RequirePhone] bit NOT NULL,
                    [AskConsent] bit NOT NULL,
                    [ConsentText] nvarchar(500) NULL,
                    [Source] int NOT NULL,
                    [CampaignId] int NULL CONSTRAINT [FK_WebForms_Campaigns_CampaignId] REFERENCES [dbo].[Campaigns] ([Id]),
                    [OwnerId] int NULL CONSTRAINT [FK_WebForms_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [BranchId] int NULL CONSTRAINT [FK_WebForms_Branches_BranchId] REFERENCES [dbo].[Branches] ([Id]),
                    [AllowedDomains] nvarchar(500) NULL,
                    [Submissions] int NOT NULL,
                    [LastSubmissionAt] datetime2 NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_WebForms_Token] ON [dbo].[WebForms] ([Token]);
                CREATE INDEX [IX_WebForms_CampaignId] ON [dbo].[WebForms] ([CampaignId]);
                CREATE INDEX [IX_WebForms_OwnerId] ON [dbo].[WebForms] ([OwnerId]);
                CREATE INDEX [IX_WebForms_BranchId] ON [dbo].[WebForms] ([BranchId]);
            END
            IF COL_LENGTH(N'dbo.Leads', N'WebFormId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Leads] ADD
                    [WebFormId] int NULL CONSTRAINT [FK_Leads_WebForms_WebFormId] REFERENCES [dbo].[WebForms] ([Id]),
                    [UtmSource] nvarchar(100) NULL,
                    [UtmMedium] nvarchar(100) NULL,
                    [UtmCampaign] nvarchar(150) NULL,
                    [LandingPage] nvarchar(500) NULL,
                    [Referrer] nvarchar(500) NULL,
                    [ConsentAt] datetime2 NULL;
                EXEC(N'CREATE INDEX [IX_Leads_WebFormId] ON [dbo].[Leads] ([WebFormId])');
            END
            """;

        // ---------- Dự báo doanh số: nhóm dự báo của cơ hội ----------
        yield return """
            IF COL_LENGTH(N'dbo.Opportunities', N'ForecastCategory') IS NULL
                ALTER TABLE [dbo].[Opportunities] ADD [ForecastCategory] int NULL;
            IF COL_LENGTH(N'dbo.Customers', N'HealthScore') IS NULL
                ALTER TABLE [dbo].[Customers] ADD [HealthScore] int NULL, [HealthUpdatedAt] datetime2 NULL;
            """;

        // ---------- Báo cáo động: trình dựng không cần SQL + kiểu biểu đồ ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[CustomReports]', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.CustomReports', N'BuilderJson') IS NULL
                ALTER TABLE [dbo].[CustomReports] ADD [BuilderJson] nvarchar(max) NULL, [ChartKind] nvarchar(10) NULL;
            """;

        // ---------- Phân quyền báo cáo + vùng dữ liệu ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ReportAccesses]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ReportAccesses] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ReportAccesses] PRIMARY KEY,
                    [ReportKey] nvarchar(60) NOT NULL,
                    [SubjectType] int NOT NULL,
                    [Subject] nvarchar(50) NOT NULL,
                    [CanView] bit NOT NULL,
                    [CanExport] bit NOT NULL,
                    [Scope] int NOT NULL,
                    [BranchIds] nvarchar(500) NULL,
                    [UpdatedById] int NULL,
                    [UpdatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_ReportAccesses_ReportKey_SubjectType_Subject] ON [dbo].[ReportAccesses] ([ReportKey], [SubjectType], [Subject]);
            END
            """;

        // ---------- Gửi báo cáo định kỳ qua email ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ReportSchedules]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ReportSchedules] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ReportSchedules] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [ReportKey] nvarchar(60) NOT NULL,
                    [Frequency] int NOT NULL,
                    [DayOfWeek] int NOT NULL,
                    [DayOfMonth] int NOT NULL,
                    [Hour] int NOT NULL,
                    [Period] int NOT NULL,
                    [RecipientIds] nvarchar(1000) NOT NULL,
                    [IncludeExcel] bit NOT NULL,
                    [PreviewRows] int NOT NULL,
                    [IsActive] bit NOT NULL,
                    [NextRunAt] datetime2 NULL,
                    [LastRunAt] datetime2 NULL,
                    [LastStatus] nvarchar(500) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_ReportSchedules_IsActive_NextRunAt] ON [dbo].[ReportSchedules] ([IsActive], [NextRunAt]);
            END
            """;

        // ---------- Tích hợp: khóa API + webhook ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ApiKeys]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ApiKeys] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ApiKeys] PRIMARY KEY,
                    [Name] nvarchar(100) NOT NULL,
                    [Prefix] nvarchar(20) NOT NULL,
                    [KeyHash] nvarchar(64) NOT NULL,
                    [UserId] int NOT NULL CONSTRAINT [FK_ApiKeys_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                    [CanWrite] bit NOT NULL,
                    [IsActive] bit NOT NULL,
                    [ExpiresAt] datetime2 NULL,
                    [LastUsedAt] datetime2 NULL,
                    [LastUsedIp] nvarchar(50) NULL,
                    [UsageCount] bigint NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_ApiKeys_KeyHash] ON [dbo].[ApiKeys] ([KeyHash]);
                CREATE INDEX [IX_ApiKeys_UserId] ON [dbo].[ApiKeys] ([UserId]);
            END
            IF OBJECT_ID(N'[dbo].[WebhookSubscriptions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[WebhookSubscriptions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_WebhookSubscriptions] PRIMARY KEY,
                    [Name] nvarchar(100) NOT NULL,
                    [Url] nvarchar(500) NOT NULL,
                    [Secret] nvarchar(1000) NOT NULL,
                    [Events] nvarchar(1000) NOT NULL,
                    [IsActive] bit NOT NULL,
                    [FailCount] int NOT NULL,
                    [LastSuccessAt] datetime2 NULL,
                    [LastFailureAt] datetime2 NULL,
                    [LastError] nvarchar(500) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
            END
            IF OBJECT_ID(N'[dbo].[WebhookDeliveries]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[WebhookDeliveries] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_WebhookDeliveries] PRIMARY KEY,
                    [SubscriptionId] int NOT NULL CONSTRAINT [FK_WebhookDeliveries_WebhookSubscriptions_SubscriptionId] REFERENCES [dbo].[WebhookSubscriptions] ([Id]),
                    [Event] nvarchar(60) NOT NULL,
                    [EntityType] nvarchar(30) NULL,
                    [EntityId] int NULL,
                    [Payload] nvarchar(max) NOT NULL,
                    [Status] int NOT NULL,
                    [Attempts] int NOT NULL,
                    [NextAttemptAt] datetime2 NULL,
                    [ResponseCode] int NULL,
                    [ResponseBody] nvarchar(1000) NULL,
                    [Error] nvarchar(500) NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [DeliveredAt] datetime2 NULL
                );
                CREATE INDEX [IX_WebhookDeliveries_Status_NextAttemptAt] ON [dbo].[WebhookDeliveries] ([Status], [NextAttemptAt]);
                CREATE INDEX [IX_WebhookDeliveries_SubscriptionId_CreatedAt] ON [dbo].[WebhookDeliveries] ([SubscriptionId], [CreatedAt]);
            END
            """;

        // ---------- Bảo vệ dữ liệu cá nhân: đồng ý, yêu cầu của chủ thể, ẩn danh hoá ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ConsentRecords]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ConsentRecords] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ConsentRecords] PRIMARY KEY,
                    [SubjectType] nvarchar(20) NOT NULL,
                    [SubjectId] int NOT NULL,
                    [Email] nvarchar(150) NULL,
                    [Purpose] int NOT NULL,
                    [Granted] bit NOT NULL,
                    [Source] int NOT NULL,
                    [Evidence] nvarchar(500) NULL,
                    [Ip] nvarchar(50) NULL,
                    [RecordedById] int NULL,
                    [RecordedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_ConsentRecords_SubjectType_SubjectId_Purpose] ON [dbo].[ConsentRecords] ([SubjectType], [SubjectId], [Purpose]);
                CREATE INDEX [IX_ConsentRecords_Email] ON [dbo].[ConsentRecords] ([Email]);
            END
            IF OBJECT_ID(N'[dbo].[DataSubjectRequests]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[DataSubjectRequests] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DataSubjectRequests] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [Type] int NOT NULL,
                    [Status] int NOT NULL,
                    [SubjectType] nvarchar(20) NULL,
                    [SubjectId] int NULL,
                    [RequesterName] nvarchar(200) NOT NULL,
                    [RequesterEmail] nvarchar(150) NULL,
                    [RequesterPhone] nvarchar(20) NULL,
                    [Channel] nvarchar(50) NULL,
                    [Details] nvarchar(2000) NULL,
                    [ReceivedAt] datetime2 NOT NULL,
                    [DueAt] datetime2 NOT NULL,
                    [AssignedToId] int NULL CONSTRAINT [FK_DataSubjectRequests_Users_AssignedToId] REFERENCES [dbo].[Users] ([Id]),
                    [Resolution] nvarchar(2000) NULL,
                    [CompletedAt] datetime2 NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_DataSubjectRequests_Number] ON [dbo].[DataSubjectRequests] ([Number]);
                CREATE INDEX [IX_DataSubjectRequests_Status_DueAt] ON [dbo].[DataSubjectRequests] ([Status], [DueAt]);
                CREATE INDEX [IX_DataSubjectRequests_AssignedToId] ON [dbo].[DataSubjectRequests] ([AssignedToId]);
            END
            IF COL_LENGTH(N'dbo.Contacts', N'AnonymizedAt') IS NULL
                ALTER TABLE [dbo].[Contacts] ADD [AnonymizedAt] datetime2 NULL;
            IF COL_LENGTH(N'dbo.Leads', N'AnonymizedAt') IS NULL
                ALTER TABLE [dbo].[Leads] ADD [AnonymizedAt] datetime2 NULL;
            IF COL_LENGTH(N'dbo.Customers', N'AnonymizedAt') IS NULL
                ALTER TABLE [dbo].[Customers] ADD [AnonymizedAt] datetime2 NULL;
            """;

        // ---------- Bản đồ quan hệ: sơ đồ tổ chức người liên hệ + hội đồng mua hàng ----------
        yield return """
            IF COL_LENGTH(N'dbo.Contacts', N'ReportsToId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Contacts] ADD
                    [ReportsToId] int NULL CONSTRAINT [FK_Contacts_Contacts_ReportsToId] REFERENCES [dbo].[Contacts] ([Id]),
                    [BuyingRole] int NULL,
                    [Attitude] int NULL,
                    [RelationshipStrength] int NULL;
                EXEC(N'CREATE INDEX [IX_Contacts_ReportsToId] ON [dbo].[Contacts] ([ReportsToId])');
            END
            IF OBJECT_ID(N'[dbo].[OpportunityContacts]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[OpportunityContacts] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_OpportunityContacts] PRIMARY KEY,
                    [OpportunityId] int NOT NULL CONSTRAINT [FK_OpportunityContacts_Opportunities_OpportunityId] REFERENCES [dbo].[Opportunities] ([Id]),
                    [ContactId] int NOT NULL CONSTRAINT [FK_OpportunityContacts_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                    [Role] int NOT NULL,
                    [Attitude] int NOT NULL,
                    [Influence] int NOT NULL,
                    [Notes] nvarchar(300) NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_OpportunityContacts_OpportunityId_ContactId] ON [dbo].[OpportunityContacts] ([OpportunityId], [ContactId]);
                CREATE INDEX [IX_OpportunityContacts_ContactId] ON [dbo].[OpportunityContacts] ([ContactId]);
            END
            """;

        // ---------- Hành trình khách hàng tự động + theo dõi mở / bấm email ----------
        yield return """
            IF COL_LENGTH(N'dbo.EmailMessages', N'OpenedAt') IS NULL
                ALTER TABLE [dbo].[EmailMessages] ADD [OpenedAt] datetime2 NULL, [ClickedAt] datetime2 NULL;
            IF OBJECT_ID(N'[dbo].[Journeys]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Journeys] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Journeys] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [Status] int NOT NULL,
                    [Entry] int NOT NULL,
                    [EntryDays] int NOT NULL,
                    [SegmentJson] nvarchar(max) NULL,
                    [AllowReentry] bit NOT NULL,
                    [ReentryDays] int NOT NULL,
                    [ExitOnConversion] bit NOT NULL,
                    [ActivatedAt] datetime2 NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL
                );
            END
            IF OBJECT_ID(N'[dbo].[JourneySteps]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[JourneySteps] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_JourneySteps] PRIMARY KEY,
                    [JourneyId] int NOT NULL CONSTRAINT [FK_JourneySteps_Journeys_JourneyId] REFERENCES [dbo].[Journeys] ([Id]),
                    [Position] int NOT NULL,
                    [Type] int NOT NULL,
                    [Subject] nvarchar(300) NULL,
                    [Body] nvarchar(max) NULL,
                    [WaitDays] int NOT NULL,
                    [WaitHours] int NOT NULL,
                    [Condition] int NULL,
                    [ConditionValue] int NULL,
                    [ElseGoto] int NULL,
                    [TaskTitle] nvarchar(200) NULL,
                    [TaskDueDays] int NOT NULL,
                    [TagId] int NULL
                );
                CREATE INDEX [IX_JourneySteps_JourneyId_Position] ON [dbo].[JourneySteps] ([JourneyId], [Position]);
            END
            IF OBJECT_ID(N'[dbo].[JourneyEnrollments]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[JourneyEnrollments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_JourneyEnrollments] PRIMARY KEY,
                    [JourneyId] int NOT NULL CONSTRAINT [FK_JourneyEnrollments_Journeys_JourneyId] REFERENCES [dbo].[Journeys] ([Id]),
                    [SubjectType] nvarchar(20) NOT NULL,
                    [SubjectId] int NOT NULL,
                    [CustomerId] int NULL,
                    [Status] int NOT NULL,
                    [StepPosition] int NOT NULL,
                    [NextRunAt] datetime2 NULL,
                    [LastEmailId] int NULL,
                    [EnrolledAt] datetime2 NOT NULL,
                    [FinishedAt] datetime2 NULL,
                    [ExitReason] nvarchar(200) NULL
                );
                CREATE INDEX [IX_JourneyEnrollments_Status_NextRunAt] ON [dbo].[JourneyEnrollments] ([Status], [NextRunAt]);
                CREATE INDEX [IX_JourneyEnrollments_JourneyId_SubjectType_SubjectId] ON [dbo].[JourneyEnrollments] ([JourneyId], [SubjectType], [SubjectId]);
            END
            IF OBJECT_ID(N'[dbo].[JourneyLogs]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[JourneyLogs] (
                    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_JourneyLogs] PRIMARY KEY,
                    [EnrollmentId] int NOT NULL,
                    [JourneyId] int NOT NULL,
                    [StepId] int NULL,
                    [StepType] int NULL,
                    [EmailMessageId] int NULL,
                    [Note] nvarchar(300) NULL,
                    [At] datetime2 NOT NULL
                );
                CREATE INDEX [IX_JourneyLogs_JourneyId_StepId] ON [dbo].[JourneyLogs] ([JourneyId], [StepId]);
                CREATE INDEX [IX_JourneyLogs_EnrollmentId] ON [dbo].[JourneyLogs] ([EnrollmentId]);
            END
            """;

        // ---------- Gợi ý bán thêm: gợi ý đã xử lý ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[UpsellActions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[UpsellActions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_UpsellActions] PRIMARY KEY,
                    [CustomerId] int NOT NULL,
                    [ProductId] int NULL,
                    [Action] int NOT NULL,
                    [OpportunityId] int NULL,
                    [ById] int NULL,
                    [At] datetime2 NOT NULL
                );
                CREATE INDEX [IX_UpsellActions_CustomerId_ProductId] ON [dbo].[UpsellActions] ([CustomerId], [ProductId]);
            END
            """;

        // ---------- Lịch thanh toán tự động của hợp đồng ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ContractPaymentPlans]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ContractPaymentPlans] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ContractPaymentPlans] PRIMARY KEY,
                    [ContractId] int NOT NULL CONSTRAINT [FK_ContractPaymentPlans_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                    [IsActive] bit NOT NULL,
                    [Periods] int NOT NULL,
                    [CycleMonths] int NOT NULL,
                    [FirstBillingDate] datetime2 NOT NULL,
                    [InvoiceLeadDays] int NOT NULL,
                    [DueDays] int NOT NULL,
                    [InvoiceMode] int NOT NULL,
                    [SendRequest] bit NOT NULL,
                    [RemindBeforeDays] int NOT NULL,
                    [RemindOverdue] bit NOT NULL,
                    [ReceiptMode] int NOT NULL,
                    [AutoReceiptMethod] nvarchar(100) NULL,
                    [SendReceipt] bit NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_ContractPaymentPlans_ContractId] ON [dbo].[ContractPaymentPlans] ([ContractId]);
            END
            IF OBJECT_ID(N'[dbo].[PaymentScheduleItems]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[PaymentScheduleItems] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PaymentScheduleItems] PRIMARY KEY,
                    [PlanId] int NOT NULL CONSTRAINT [FK_PaymentScheduleItems_ContractPaymentPlans_PlanId] REFERENCES [dbo].[ContractPaymentPlans] ([Id]),
                    [ContractId] int NOT NULL,
                    [Seq] int NOT NULL,
                    [PeriodFrom] datetime2 NOT NULL,
                    [PeriodTo] datetime2 NOT NULL,
                    [BillingDate] datetime2 NOT NULL,
                    [DueDate] datetime2 NOT NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [InvoiceId] int NULL,
                    [Skipped] bit NOT NULL,
                    [RequestSentAt] datetime2 NULL,
                    [ReminderSentAt] datetime2 NULL,
                    [OverdueRemindedAt] datetime2 NULL,
                    [ReceiptSentAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_PaymentScheduleItems_PlanId_Seq] ON [dbo].[PaymentScheduleItems] ([PlanId], [Seq]);
                CREATE INDEX [IX_PaymentScheduleItems_ContractId] ON [dbo].[PaymentScheduleItems] ([ContractId]);
                CREATE INDEX [IX_PaymentScheduleItems_InvoiceId] ON [dbo].[PaymentScheduleItems] ([InvoiceId]);
            END
            """;

        // ---------- Mẫu chứng từ Word (trộn trường) ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[DocumentTemplates]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[DocumentTemplates] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DocumentTemplates] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [DocType] nvarchar(30) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [FileName] nvarchar(200) NOT NULL,
                    [Content] varbinary(max) NOT NULL,
                    [Size] int NOT NULL,
                    [IsDefault] bit NOT NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL
                );
                CREATE INDEX [IX_DocumentTemplates_DocType_IsActive] ON [dbo].[DocumentTemplates] ([DocType], [IsActive]);
            END
            """;

        // ---------- Khách hàng thân thiết: điểm thưởng ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'LoyaltyPoints') IS NULL
                ALTER TABLE [dbo].[Customers] ADD
                    [LoyaltyPoints] int NOT NULL CONSTRAINT [DF_Customers_LoyaltyPoints] DEFAULT 0,
                    [LoyaltyLifetime] int NOT NULL CONSTRAINT [DF_Customers_LoyaltyLifetime] DEFAULT 0,
                    [LoyaltyTierId] int NULL;
            IF OBJECT_ID(N'[dbo].[LoyaltyTransactions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[LoyaltyTransactions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_LoyaltyTransactions] PRIMARY KEY,
                    [CustomerId] int NOT NULL CONSTRAINT [FK_LoyaltyTransactions_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [Type] int NOT NULL,
                    [Points] int NOT NULL,
                    [Remaining] int NOT NULL,
                    [ExpiresAt] datetime2 NULL,
                    [Reversed] bit NOT NULL,
                    [PaymentId] int NULL,
                    [Description] nvarchar(500) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_LoyaltyTransactions_CustomerId_CreatedAt] ON [dbo].[LoyaltyTransactions] ([CustomerId], [CreatedAt]);
                CREATE INDEX [IX_LoyaltyTransactions_PaymentId] ON [dbo].[LoyaltyTransactions] ([PaymentId]);
            END
            """;

        // ---------- Kế hoạch bán hàng ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[SalesPlans]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesPlans] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesPlans] PRIMARY KEY,
                    [BranchId] int NOT NULL CONSTRAINT [FK_SalesPlans_Branches_BranchId] REFERENCES [dbo].[Branches] ([Id]),
                    [Number] nvarchar(30) NOT NULL,
                    [Title] nvarchar(200) NOT NULL,
                    [Year] int NOT NULL,
                    [FromMonth] int NOT NULL,
                    [ToMonth] int NOT NULL,
                    [Status] int NOT NULL,
                    [Objectives] nvarchar(4000) NULL,
                    [CreatedById] int NULL CONSTRAINT [FK_SalesPlans_Users_CreatedById] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL,
                    [SubmittedAt] datetime2 NULL,
                    [ApprovedById] int NULL CONSTRAINT [FK_SalesPlans_Users_ApprovedById] REFERENCES [dbo].[Users] ([Id]),
                    [ApprovedAt] datetime2 NULL,
                    [ApprovalNote] nvarchar(1000) NULL,
                    [KpiAppliedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_SalesPlans_Number] ON [dbo].[SalesPlans] ([Number]);
                CREATE INDEX [IX_SalesPlans_Year_Status] ON [dbo].[SalesPlans] ([Year], [Status]);
                CREATE INDEX [IX_SalesPlans_BranchId] ON [dbo].[SalesPlans] ([BranchId]);
                CREATE INDEX [IX_SalesPlans_CreatedById] ON [dbo].[SalesPlans] ([CreatedById]);
                CREATE INDEX [IX_SalesPlans_ApprovedById] ON [dbo].[SalesPlans] ([ApprovedById]);
            END
            IF OBJECT_ID(N'[dbo].[SalesPlanMonths]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesPlanMonths] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesPlanMonths] PRIMARY KEY,
                    [SalesPlanId] int NOT NULL CONSTRAINT [FK_SalesPlanMonths_SalesPlans_SalesPlanId] REFERENCES [dbo].[SalesPlans] ([Id]),
                    [Month] int NOT NULL,
                    [Revenue] decimal(18,0) NOT NULL,
                    [Collection] decimal(18,0) NOT NULL,
                    [Contracts] int NOT NULL,
                    [NewCustomers] int NOT NULL
                );
                CREATE UNIQUE INDEX [IX_SalesPlanMonths_SalesPlanId_Month] ON [dbo].[SalesPlanMonths] ([SalesPlanId], [Month]);
            END
            IF OBJECT_ID(N'[dbo].[SalesPlanProducts]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesPlanProducts] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesPlanProducts] PRIMARY KEY,
                    [SalesPlanId] int NOT NULL CONSTRAINT [FK_SalesPlanProducts_SalesPlans_SalesPlanId] REFERENCES [dbo].[SalesPlans] ([Id]),
                    [Category] nvarchar(100) NOT NULL,
                    [Revenue] decimal(18,0) NOT NULL,
                    [Note] nvarchar(300) NULL,
                    [SortOrder] int NOT NULL
                );
                CREATE INDEX [IX_SalesPlanProducts_SalesPlanId] ON [dbo].[SalesPlanProducts] ([SalesPlanId]);
            END
            IF OBJECT_ID(N'[dbo].[SalesPlanMembers]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesPlanMembers] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesPlanMembers] PRIMARY KEY,
                    [SalesPlanId] int NOT NULL CONSTRAINT [FK_SalesPlanMembers_SalesPlans_SalesPlanId] REFERENCES [dbo].[SalesPlans] ([Id]),
                    [UserId] int NOT NULL CONSTRAINT [FK_SalesPlanMembers_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                    [SharePercent] decimal(5,2) NOT NULL
                );
                CREATE UNIQUE INDEX [IX_SalesPlanMembers_SalesPlanId_UserId] ON [dbo].[SalesPlanMembers] ([SalesPlanId], [UserId]);
                CREATE INDEX [IX_SalesPlanMembers_UserId] ON [dbo].[SalesPlanMembers] ([UserId]);
            END
            IF OBJECT_ID(N'[dbo].[SalesPlanActions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesPlanActions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesPlanActions] PRIMARY KEY,
                    [SalesPlanId] int NOT NULL CONSTRAINT [FK_SalesPlanActions_SalesPlans_SalesPlanId] REFERENCES [dbo].[SalesPlans] ([Id]),
                    [Title] nvarchar(200) NOT NULL,
                    [Description] nvarchar(1000) NULL,
                    [OwnerId] int NULL CONSTRAINT [FK_SalesPlanActions_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [StartDate] datetime2 NULL,
                    [DueDate] datetime2 NULL,
                    [Budget] decimal(18,0) NOT NULL,
                    [ActivityId] int NULL,
                    [DoneAt] datetime2 NULL,
                    [SortOrder] int NOT NULL
                );
                CREATE INDEX [IX_SalesPlanActions_SalesPlanId] ON [dbo].[SalesPlanActions] ([SalesPlanId]);
                CREATE INDEX [IX_SalesPlanActions_OwnerId] ON [dbo].[SalesPlanActions] ([OwnerId]);
            END
            """;

        // ---------- Khách hàng cá nhân (B2C): loại hình, giới tính, ngày sinh, CCCD ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'Kind') IS NULL
                ALTER TABLE [dbo].[Customers] ADD
                    [Kind] int NOT NULL CONSTRAINT [DF_Customers_Kind] DEFAULT 1,
                    [Gender] int NULL,
                    [BirthDate] datetime2 NULL,
                    [IdNumber] nvarchar(20) NULL;
            """;

        // ---------- Hộp thư hợp nhất & định danh xuyên kênh ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[ChannelIdentities]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ChannelIdentities] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ChannelIdentities] PRIMARY KEY,
                    [Channel] int NOT NULL,
                    [ExternalId] nvarchar(200) NOT NULL,
                    [DisplayName] nvarchar(150) NULL,
                    [Email] nvarchar(150) NULL,
                    [Phone] nvarchar(30) NULL,
                    [CustomerId] int NULL CONSTRAINT [FK_ChannelIdentities_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ContactId] int NULL CONSTRAINT [FK_ChannelIdentities_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                    [LeadId] int NULL CONSTRAINT [FK_ChannelIdentities_Leads_LeadId] REFERENCES [dbo].[Leads] ([Id]),
                    [CreatedAt] datetime2 NOT NULL,
                    [LastSeenAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_ChannelIdentities_Channel_ExternalId] ON [dbo].[ChannelIdentities] ([Channel], [ExternalId]);
                CREATE INDEX [IX_ChannelIdentities_CustomerId] ON [dbo].[ChannelIdentities] ([CustomerId]);
                CREATE INDEX [IX_ChannelIdentities_ContactId] ON [dbo].[ChannelIdentities] ([ContactId]);
                CREATE INDEX [IX_ChannelIdentities_LeadId] ON [dbo].[ChannelIdentities] ([LeadId]);
            END
            IF OBJECT_ID(N'[dbo].[Conversations]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Conversations] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Conversations] PRIMARY KEY,
                    [Number] nvarchar(20) NOT NULL,
                    [Channel] int NOT NULL,
                    [IdentityId] int NOT NULL CONSTRAINT [FK_Conversations_ChannelIdentities_IdentityId] REFERENCES [dbo].[ChannelIdentities] ([Id]),
                    [Subject] nvarchar(200) NULL,
                    [Status] int NOT NULL,
                    [AssignedToId] int NULL CONSTRAINT [FK_Conversations_Users_AssignedToId] REFERENCES [dbo].[Users] ([Id]),
                    [CustomerId] int NULL CONSTRAINT [FK_Conversations_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ContactId] int NULL CONSTRAINT [FK_Conversations_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                    [LeadId] int NULL CONSTRAINT [FK_Conversations_Leads_LeadId] REFERENCES [dbo].[Leads] ([Id]),
                    [TicketId] int NULL CONSTRAINT [FK_Conversations_Tickets_TicketId] REFERENCES [dbo].[Tickets] ([Id]),
                    [HasUnread] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [LastMessageAt] datetime2 NOT NULL,
                    [LastInboundAt] datetime2 NULL,
                    [FirstResponseDueAt] datetime2 NULL,
                    [FirstRespondedAt] datetime2 NULL,
                    [ClosedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_Conversations_Number] ON [dbo].[Conversations] ([Number]);
                CREATE INDEX [IX_Conversations_Status_LastMessageAt] ON [dbo].[Conversations] ([Status], [LastMessageAt]);
                CREATE INDEX [IX_Conversations_IdentityId] ON [dbo].[Conversations] ([IdentityId]);
                CREATE INDEX [IX_Conversations_AssignedToId] ON [dbo].[Conversations] ([AssignedToId]);
                CREATE INDEX [IX_Conversations_CustomerId] ON [dbo].[Conversations] ([CustomerId]);
                CREATE INDEX [IX_Conversations_ContactId] ON [dbo].[Conversations] ([ContactId]);
                CREATE INDEX [IX_Conversations_LeadId] ON [dbo].[Conversations] ([LeadId]);
                CREATE INDEX [IX_Conversations_TicketId] ON [dbo].[Conversations] ([TicketId]);
            END
            IF OBJECT_ID(N'[dbo].[ConversationMessages]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ConversationMessages] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ConversationMessages] PRIMARY KEY,
                    [ConversationId] int NOT NULL CONSTRAINT [FK_ConversationMessages_Conversations_ConversationId] REFERENCES [dbo].[Conversations] ([Id]),
                    [Direction] int NOT NULL,
                    [Body] nvarchar(4000) NOT NULL,
                    [AuthorId] int NULL CONSTRAINT [FK_ConversationMessages_Users_AuthorId] REFERENCES [dbo].[Users] ([Id]),
                    [AuthorName] nvarchar(150) NULL,
                    [EmailMessageId] int NULL,
                    [ExternalId] nvarchar(300) NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_ConversationMessages_ConversationId] ON [dbo].[ConversationMessages] ([ConversationId]);
                CREATE INDEX [IX_ConversationMessages_AuthorId] ON [dbo].[ConversationMessages] ([AuthorId]);
            END
            """;

        // ---------- Phân khúc RFM ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'RfmSegment') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Customers] ADD [RfmSegment] int NULL, [RfmScore] nvarchar(3) NULL, [RfmUpdatedAt] datetime2 NULL;
                EXEC(N'CREATE INDEX [IX_Customers_RfmSegment] ON [dbo].[Customers] ([RfmSegment])');
            END
            """;

        // ---------- Khuyến mãi & voucher ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[Promotions]', N'U') IS NULL
                CREATE TABLE [dbo].[Promotions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Promotions] PRIMARY KEY,
                    [Name] nvarchar(150) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [Kind] int NOT NULL,
                    [Value] decimal(18,2) NOT NULL,
                    [MaxDiscount] decimal(18,0) NOT NULL,
                    [MinOrder] decimal(18,0) NOT NULL,
                    [StartDate] datetime2 NOT NULL,
                    [EndDate] datetime2 NULL,
                    [UsageLimit] int NULL,
                    [PerCustomerLimit] int NOT NULL,
                    [ValidDays] int NOT NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
            IF OBJECT_ID(N'[dbo].[Vouchers]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Vouchers] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Vouchers] PRIMARY KEY,
                    [PromotionId] int NOT NULL CONSTRAINT [FK_Vouchers_Promotions_PromotionId] REFERENCES [dbo].[Promotions] ([Id]),
                    [Code] nvarchar(30) NOT NULL,
                    [CustomerId] int NULL CONSTRAINT [FK_Vouchers_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ExpiresAt] datetime2 NULL,
                    [SourceJourneyId] int NULL,
                    [IsRevoked] bit NOT NULL,
                    [CreatedById] int NULL,
                    [IssuedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Vouchers_Code] ON [dbo].[Vouchers] ([Code]);
                CREATE INDEX [IX_Vouchers_PromotionId] ON [dbo].[Vouchers] ([PromotionId]);
                CREATE INDEX [IX_Vouchers_CustomerId] ON [dbo].[Vouchers] ([CustomerId]);
            END
            IF OBJECT_ID(N'[dbo].[VoucherRedemptions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[VoucherRedemptions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_VoucherRedemptions] PRIMARY KEY,
                    [VoucherId] int NOT NULL CONSTRAINT [FK_VoucherRedemptions_Vouchers_VoucherId] REFERENCES [dbo].[Vouchers] ([Id]),
                    [CustomerId] int NULL,
                    [QuoteId] int NULL,
                    [InvoiceId] int NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [Status] int NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UsedAt] datetime2 NULL
                );
                CREATE INDEX [IX_VoucherRedemptions_VoucherId] ON [dbo].[VoucherRedemptions] ([VoucherId]);
                CREATE INDEX [IX_VoucherRedemptions_QuoteId] ON [dbo].[VoucherRedemptions] ([QuoteId]);
                CREATE INDEX [IX_VoucherRedemptions_InvoiceId] ON [dbo].[VoucherRedemptions] ([InvoiceId]);
                CREATE INDEX [IX_VoucherRedemptions_CustomerId] ON [dbo].[VoucherRedemptions] ([CustomerId]);
            END
            IF COL_LENGTH(N'dbo.Quotes', N'VoucherCode') IS NULL
                ALTER TABLE [dbo].[Quotes] ADD [VoucherCode] nvarchar(30) NULL, [VoucherDiscount] decimal(18,0) NOT NULL CONSTRAINT [DF_Quotes_VoucherDiscount] DEFAULT 0;
            IF COL_LENGTH(N'dbo.Invoices', N'VoucherCode') IS NULL
                ALTER TABLE [dbo].[Invoices] ADD [VoucherCode] nvarchar(30) NULL, [VoucherDiscount] decimal(18,0) NOT NULL CONSTRAINT [DF_Invoices_VoucherDiscount] DEFAULT 0;
            """;

        // ---------- Đổi điểm thưởng lấy voucher ----------
        yield return """
            IF COL_LENGTH(N'dbo.Promotions', N'PointsCost') IS NULL
                ALTER TABLE [dbo].[Promotions] ADD [PointsCost] int NULL;
            IF COL_LENGTH(N'dbo.Vouchers', N'PointsSpent') IS NULL
                ALTER TABLE [dbo].[Vouchers] ADD [PointsSpent] int NOT NULL CONSTRAINT [DF_Vouchers_PointsSpent] DEFAULT 0;
            IF COL_LENGTH(N'dbo.LoyaltyTransactions', N'VoucherId') IS NULL
                ALTER TABLE [dbo].[LoyaltyTransactions] ADD [VoucherId] int NULL;
            """;

        // ---------- Đối soát ngân hàng ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[BankStatements]', N'U') IS NULL
                CREATE TABLE [dbo].[BankStatements] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_BankStatements] PRIMARY KEY,
                    [FileName] nvarchar(255) NOT NULL,
                    [BankAccount] nvarchar(100) NULL,
                    [FromDate] datetime2 NULL,
                    [ToDate] datetime2 NULL,
                    [LineCount] int NOT NULL,
                    [DuplicateCount] int NOT NULL,
                    [ImportedById] int NULL,
                    [ImportedAt] datetime2 NOT NULL
                );
            IF OBJECT_ID(N'[dbo].[BankTransactions]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[BankTransactions] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_BankTransactions] PRIMARY KEY,
                    [StatementId] int NOT NULL CONSTRAINT [FK_BankTransactions_BankStatements_StatementId] REFERENCES [dbo].[BankStatements] ([Id]),
                    [TxDate] datetime2 NOT NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [Description] nvarchar(500) NULL,
                    [Reference] nvarchar(100) NULL,
                    [PayerName] nvarchar(200) NULL,
                    [PayerAccount] nvarchar(50) NULL,
                    [Fingerprint] nvarchar(64) NOT NULL,
                    [Status] int NOT NULL,
                    [InvoiceId] int NULL,
                    [CustomerId] int NULL,
                    [MatchScore] int NOT NULL,
                    [MatchNote] nvarchar(300) NULL,
                    [PaymentId] int NULL,
                    [ProcessedById] int NULL,
                    [ProcessedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_BankTransactions_Fingerprint] ON [dbo].[BankTransactions] ([Fingerprint]);
                CREATE INDEX [IX_BankTransactions_StatementId] ON [dbo].[BankTransactions] ([StatementId]);
                CREATE INDEX [IX_BankTransactions_Status] ON [dbo].[BankTransactions] ([Status]);
                CREATE INDEX [IX_BankTransactions_PaymentId] ON [dbo].[BankTransactions] ([PaymentId]);
            END
            """;

        // ---------- Hạn mức tín dụng & luồng duyệt nhiều cấp ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'CreditLimit') IS NULL
                ALTER TABLE [dbo].[Customers] ADD [CreditLimit] decimal(18,0) NULL, [CreditDays] int NULL;
            IF OBJECT_ID(N'[dbo].[ApprovalRequests]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ApprovalRequests] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ApprovalRequests] PRIMARY KEY,
                    [Kind] int NOT NULL,
                    [EntityType] nvarchar(30) NOT NULL,
                    [EntityId] int NOT NULL,
                    [Title] nvarchar(300) NOT NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [BranchId] int NOT NULL,
                    [Reason] nvarchar(1000) NULL,
                    [Status] int NOT NULL,
                    [CurrentLevel] int NOT NULL,
                    [RequestedById] int NULL CONSTRAINT [FK_ApprovalRequests_Users_RequestedById] REFERENCES [dbo].[Users] ([Id]),
                    [RequestedAt] datetime2 NOT NULL,
                    [DecidedAt] datetime2 NULL
                );
                CREATE INDEX [IX_ApprovalRequests_EntityType_EntityId] ON [dbo].[ApprovalRequests] ([EntityType], [EntityId]);
                CREATE INDEX [IX_ApprovalRequests_Status] ON [dbo].[ApprovalRequests] ([Status]);
                CREATE INDEX [IX_ApprovalRequests_RequestedById] ON [dbo].[ApprovalRequests] ([RequestedById]);
            END
            IF OBJECT_ID(N'[dbo].[ApprovalSteps]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ApprovalSteps] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ApprovalSteps] PRIMARY KEY,
                    [RequestId] int NOT NULL CONSTRAINT [FK_ApprovalSteps_ApprovalRequests_RequestId] REFERENCES [dbo].[ApprovalRequests] ([Id]),
                    [Level] int NOT NULL,
                    [Label] nvarchar(100) NULL,
                    [ApproverRole] nvarchar(20) NULL,
                    [ApproverUserId] int NULL,
                    [Status] int NOT NULL,
                    [DecidedById] int NULL,
                    [DecidedAt] datetime2 NULL,
                    [Comment] nvarchar(1000) NULL
                );
                CREATE INDEX [IX_ApprovalSteps_RequestId] ON [dbo].[ApprovalSteps] ([RequestId]);
            END
            IF OBJECT_ID(N'[dbo].[ApprovalDelegations]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ApprovalDelegations] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ApprovalDelegations] PRIMARY KEY,
                    [FromUserId] int NOT NULL CONSTRAINT [FK_ApprovalDelegations_Users_FromUserId] REFERENCES [dbo].[Users] ([Id]),
                    [ToUserId] int NOT NULL CONSTRAINT [FK_ApprovalDelegations_Users_ToUserId] REFERENCES [dbo].[Users] ([Id]),
                    [FromDate] datetime2 NOT NULL,
                    [ToDate] datetime2 NOT NULL,
                    [Note] nvarchar(300) NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_ApprovalDelegations_FromUserId] ON [dbo].[ApprovalDelegations] ([FromUserId]);
                CREATE INDEX [IX_ApprovalDelegations_ToUserId] ON [dbo].[ApprovalDelegations] ([ToUserId]);
            END
            """;

        // ---------- Khách chấp nhận báo giá trên cổng ----------
        yield return """
            IF OBJECT_ID(N'[dbo].[QuoteResponses]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[QuoteResponses] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_QuoteResponses] PRIMARY KEY,
                    [QuoteId] int NOT NULL CONSTRAINT [FK_QuoteResponses_Quotes_QuoteId] REFERENCES [dbo].[Quotes] ([Id]),
                    [ContactId] int NOT NULL,
                    [Accepted] bit NOT NULL,
                    [SignerName] nvarchar(150) NULL,
                    [SignerTitle] nvarchar(150) NULL,
                    [SignatureAttachmentId] int NULL,
                    [OtpVerified] bit NOT NULL,
                    [Reason] nvarchar(1000) NULL,
                    [Total] decimal(18,0) NOT NULL,
                    [IpAddress] nvarchar(64) NULL,
                    [UserAgent] nvarchar(300) NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_QuoteResponses_QuoteId] ON [dbo].[QuoteResponses] ([QuoteId]);
            END
            """;

        // ---------- Chương trình giới thiệu ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'ReferredById') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Customers] ADD [ReferredById] int NULL;
                EXEC(N'CREATE INDEX [IX_Customers_ReferredById] ON [dbo].[Customers] ([ReferredById])');
            END
            IF COL_LENGTH(N'dbo.Leads', N'ReferredById') IS NULL
                ALTER TABLE [dbo].[Leads] ADD [ReferredById] int NULL;
            IF OBJECT_ID(N'[dbo].[ReferralRewards]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ReferralRewards] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ReferralRewards] PRIMARY KEY,
                    [ReferrerId] int NOT NULL,
                    [ReferredId] int NOT NULL,
                    [PaymentId] int NULL,
                    [PaidAmount] decimal(18,0) NOT NULL,
                    [Points] int NOT NULL,
                    [VoucherId] int NULL,
                    [Note] nvarchar(300) NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_ReferralRewards_ReferredId] ON [dbo].[ReferralRewards] ([ReferredId]);
                CREATE INDEX [IX_ReferralRewards_ReferrerId] ON [dbo].[ReferralRewards] ([ReferrerId]);
            END
            """;

        // ---------- Bảo hành & bảo trì định kỳ ----------
        yield return """
            IF COL_LENGTH(N'dbo.Products', N'MaintenanceMonths') IS NULL
                ALTER TABLE [dbo].[Products] ADD [MaintenanceMonths] int NULL;
            IF OBJECT_ID(N'[dbo].[CustomerAssets]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[CustomerAssets] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CustomerAssets] PRIMARY KEY,
                    [CustomerId] int NOT NULL CONSTRAINT [FK_CustomerAssets_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ProductId] int NULL CONSTRAINT [FK_CustomerAssets_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Name] nvarchar(200) NOT NULL,
                    [SerialNumber] nvarchar(200) NULL,
                    [Quantity] decimal(18,2) NOT NULL,
                    [Location] nvarchar(200) NULL,
                    [InvoiceId] int NULL,
                    [ContractId] int NULL,
                    [InstalledAt] datetime2 NOT NULL,
                    [WarrantyEnd] datetime2 NULL,
                    [MaintenanceMonths] int NULL,
                    [NextMaintenanceDate] datetime2 NULL,
                    [LastMaintenanceDate] datetime2 NULL,
                    [MaintenanceTaskFor] datetime2 NULL,
                    [WarrantyNotifiedAt] datetime2 NULL,
                    [IsRetired] bit NOT NULL,
                    [Notes] nvarchar(500) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_CustomerAssets_CustomerId] ON [dbo].[CustomerAssets] ([CustomerId]);
                CREATE INDEX [IX_CustomerAssets_ProductId] ON [dbo].[CustomerAssets] ([ProductId]);
                CREATE INDEX [IX_CustomerAssets_InvoiceId] ON [dbo].[CustomerAssets] ([InvoiceId]);
                CREATE INDEX [IX_CustomerAssets_NextMaintenanceDate] ON [dbo].[CustomerAssets] ([NextMaintenanceDate]);
            END
            IF OBJECT_ID(N'[dbo].[AssetVisits]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[AssetVisits] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_AssetVisits] PRIMARY KEY,
                    [AssetId] int NOT NULL CONSTRAINT [FK_AssetVisits_CustomerAssets_AssetId] REFERENCES [dbo].[CustomerAssets] ([Id]),
                    [VisitDate] datetime2 NOT NULL,
                    [Kind] int NOT NULL,
                    [Notes] nvarchar(1000) NULL,
                    [Cost] decimal(18,0) NOT NULL,
                    [TicketId] int NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_AssetVisits_AssetId] ON [dbo].[AssetVisits] ([AssetId]);
            END
            """;

        // ---------- Hợp đồng dịch vụ có SLA, khiếu nại & đổi trả ----------
        yield return """
            IF COL_LENGTH(N'dbo.Contracts', N'ServiceVisitsPerYear') IS NULL
                ALTER TABLE [dbo].[Contracts] ADD [ServiceVisitsPerYear] int NULL;
            IF COL_LENGTH(N'dbo.CustomerAssets', N'ServiceContractId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[CustomerAssets] ADD [ServiceContractId] int NULL;
                EXEC(N'CREATE INDEX [IX_CustomerAssets_ServiceContractId] ON [dbo].[CustomerAssets] ([ServiceContractId])');
            END
            IF COL_LENGTH(N'dbo.AssetVisits', N'ContractId') IS NULL
                ALTER TABLE [dbo].[AssetVisits] ADD [ContractId] int NULL;
            IF COL_LENGTH(N'dbo.Tickets', N'AssetId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Tickets] ADD [AssetId] int NULL;
                EXEC(N'CREATE INDEX [IX_Tickets_AssetId] ON [dbo].[Tickets] ([AssetId])');
            END
            IF OBJECT_ID(N'[dbo].[Complaints]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Complaints] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Complaints] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [CustomerId] int NOT NULL CONSTRAINT [FK_Complaints_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ContactId] int NULL,
                    [InvoiceId] int NULL,
                    [AssetId] int NULL,
                    [ProductId] int NULL,
                    [TicketId] int NULL,
                    [Subject] nvarchar(200) NOT NULL,
                    [Description] nvarchar(4000) NULL,
                    [Category] int NOT NULL,
                    [Severity] int NOT NULL,
                    [Status] int NOT NULL,
                    [DueDate] datetime2 NOT NULL,
                    [RootCause] nvarchar(500) NULL,
                    [Resolution] int NOT NULL,
                    [ResolutionNote] nvarchar(2000) NULL,
                    [VoucherId] int NULL,
                    [ReplacementAssetId] int NULL,
                    [OwnerId] int NULL CONSTRAINT [FK_Complaints_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [ResolvedAt] datetime2 NULL,
                    [OverdueNotifiedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_Complaints_Number] ON [dbo].[Complaints] ([Number]);
                CREATE INDEX [IX_Complaints_CustomerId] ON [dbo].[Complaints] ([CustomerId]);
                CREATE INDEX [IX_Complaints_OwnerId] ON [dbo].[Complaints] ([OwnerId]);
                CREATE INDEX [IX_Complaints_InvoiceId] ON [dbo].[Complaints] ([InvoiceId]);
                CREATE INDEX [IX_Complaints_Status] ON [dbo].[Complaints] ([Status]);
            END
            IF OBJECT_ID(N'[dbo].[ComplaintLines]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[ComplaintLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ComplaintLines] PRIMARY KEY,
                    [ComplaintId] int NOT NULL CONSTRAINT [FK_ComplaintLines_Complaints_ComplaintId] REFERENCES [dbo].[Complaints] ([Id]),
                    [InvoiceLineId] int NULL,
                    [ProductId] int NULL,
                    [Description] nvarchar(500) NOT NULL,
                    [Quantity] decimal(18,2) NOT NULL,
                    [UnitPrice] decimal(18,0) NOT NULL,
                    [Amount] decimal(18,0) NOT NULL
                );
                CREATE INDEX [IX_ComplaintLines_ComplaintId] ON [dbo].[ComplaintLines] ([ComplaintId]);
            END
            IF OBJECT_ID(N'[dbo].[Refunds]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Refunds] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Refunds] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [CustomerId] int NOT NULL CONSTRAINT [FK_Refunds_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [ComplaintId] int NULL,
                    [InvoiceId] int NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [Method] nvarchar(100) NULL,
                    [Reference] nvarchar(100) NULL,
                    [Reason] nvarchar(500) NULL,
                    [Status] int NOT NULL,
                    [PaidAt] datetime2 NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Refunds_Number] ON [dbo].[Refunds] ([Number]);
                CREATE INDEX [IX_Refunds_CustomerId] ON [dbo].[Refunds] ([CustomerId]);
                CREATE INDEX [IX_Refunds_ComplaintId] ON [dbo].[Refunds] ([ComplaintId]);
            END
            """;

        // ---------- Chăm sóc định kỳ, chi phí bán hàng ----------
        yield return """
            IF COL_LENGTH(N'dbo.Customers', N'CareIntervalDays') IS NULL
                ALTER TABLE [dbo].[Customers] ADD [CareIntervalDays] int NULL, [CareTaskDue] datetime2 NULL;
            IF OBJECT_ID(N'[dbo].[Expenses]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Expenses] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Expenses] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [OwnerId] int NULL CONSTRAINT [FK_Expenses_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [ExpenseDate] datetime2 NOT NULL,
                    [Category] int NOT NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [Description] nvarchar(500) NOT NULL,
                    [CustomerId] int NULL CONSTRAINT [FK_Expenses_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [OpportunityId] int NULL,
                    [ContractId] int NULL,
                    [Status] int NOT NULL,
                    [SubmittedAt] datetime2 NULL,
                    [DecidedAt] datetime2 NULL,
                    [RejectReason] nvarchar(500) NULL,
                    [PaidAt] datetime2 NULL,
                    [PaidById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Expenses_Number] ON [dbo].[Expenses] ([Number]);
                CREATE INDEX [IX_Expenses_OwnerId] ON [dbo].[Expenses] ([OwnerId]);
                CREATE INDEX [IX_Expenses_CustomerId] ON [dbo].[Expenses] ([CustomerId]);
                CREATE INDEX [IX_Expenses_OpportunityId] ON [dbo].[Expenses] ([OpportunityId]);
                CREATE INDEX [IX_Expenses_Status] ON [dbo].[Expenses] ([Status]);
            END
            """;

        // ---------- Đối thủ cạnh tranh, đơn hàng, giao hàng, tồn kho ----------
        yield return """
            IF COL_LENGTH(N'dbo.Products', N'MinStock') IS NULL
                ALTER TABLE [dbo].[Products] ADD [MinStock] decimal(18,2) NULL;
            IF COL_LENGTH(N'dbo.Invoices', N'SalesOrderId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[Invoices] ADD [SalesOrderId] int NULL;
                EXEC(N'CREATE INDEX [IX_Invoices_SalesOrderId] ON [dbo].[Invoices] ([SalesOrderId])');
            END
            IF COL_LENGTH(N'dbo.InvoiceLines', N'SalesOrderLineId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[InvoiceLines] ADD [SalesOrderLineId] int NULL;
                EXEC(N'CREATE INDEX [IX_InvoiceLines_SalesOrderLineId] ON [dbo].[InvoiceLines] ([SalesOrderLineId])');
            END
            IF OBJECT_ID(N'[dbo].[Competitors]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Competitors] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Competitors] PRIMARY KEY,
                    [Name] nvarchar(200) NOT NULL,
                    [Website] nvarchar(200) NULL,
                    [Products] nvarchar(1000) NULL,
                    [Strengths] nvarchar(1000) NULL,
                    [Weaknesses] nvarchar(1000) NULL,
                    [Tactics] nvarchar(1000) NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Competitors_Name] ON [dbo].[Competitors] ([Name]);
            END
            IF OBJECT_ID(N'[dbo].[OpportunityCompetitors]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[OpportunityCompetitors] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_OpportunityCompetitors] PRIMARY KEY,
                    [OpportunityId] int NOT NULL CONSTRAINT [FK_OpportunityCompetitors_Opportunities_OpportunityId] REFERENCES [dbo].[Opportunities] ([Id]),
                    [CompetitorId] int NOT NULL CONSTRAINT [FK_OpportunityCompetitors_Competitors_CompetitorId] REFERENCES [dbo].[Competitors] ([Id]),
                    [Price] decimal(18,0) NULL,
                    [Notes] nvarchar(500) NULL,
                    [IsWinner] bit NOT NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_OpportunityCompetitors_OpportunityId_CompetitorId] ON [dbo].[OpportunityCompetitors] ([OpportunityId], [CompetitorId]);
                CREATE INDEX [IX_OpportunityCompetitors_CompetitorId] ON [dbo].[OpportunityCompetitors] ([CompetitorId]);
            END
            IF OBJECT_ID(N'[dbo].[Warehouses]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Warehouses] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Warehouses] PRIMARY KEY,
                    [Code] nvarchar(20) NOT NULL,
                    [Name] nvarchar(200) NOT NULL,
                    [Address] nvarchar(300) NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Warehouses_Code] ON [dbo].[Warehouses] ([Code]);
            END
            IF OBJECT_ID(N'[dbo].[SalesOrders]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesOrders] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesOrders] PRIMARY KEY,
                    [BranchId] int NOT NULL CONSTRAINT [FK_SalesOrders_Branches_BranchId] REFERENCES [dbo].[Branches] ([Id]),
                    [Number] nvarchar(30) NOT NULL,
                    [CustomerId] int NOT NULL CONSTRAINT [FK_SalesOrders_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                    [QuoteId] int NULL,
                    [ContractId] int NULL,
                    [OpportunityId] int NULL,
                    [OrderDate] datetime2 NOT NULL,
                    [RequestedDate] datetime2 NULL,
                    [WarehouseId] int NULL CONSTRAINT [FK_SalesOrders_Warehouses_WarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [ShippingAddress] nvarchar(500) NULL,
                    [ReceiverName] nvarchar(100) NULL,
                    [ReceiverPhone] nvarchar(30) NULL,
                    [Status] int NOT NULL,
                    [VatPercent] decimal(5,2) NOT NULL,
                    [SubTotal] decimal(18,0) NOT NULL,
                    [VatAmount] decimal(18,0) NOT NULL,
                    [Total] decimal(18,0) NOT NULL,
                    [OwnerId] int NULL CONSTRAINT [FK_SalesOrders_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [Notes] nvarchar(1000) NULL,
                    [CancelReason] nvarchar(500) NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [ConfirmedAt] datetime2 NULL,
                    [ClosedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_SalesOrders_Number] ON [dbo].[SalesOrders] ([Number]);
                CREATE INDEX [IX_SalesOrders_BranchId] ON [dbo].[SalesOrders] ([BranchId]);
                CREATE INDEX [IX_SalesOrders_CustomerId] ON [dbo].[SalesOrders] ([CustomerId]);
                CREATE INDEX [IX_SalesOrders_QuoteId] ON [dbo].[SalesOrders] ([QuoteId]);
                CREATE INDEX [IX_SalesOrders_ContractId] ON [dbo].[SalesOrders] ([ContractId]);
                CREATE INDEX [IX_SalesOrders_WarehouseId] ON [dbo].[SalesOrders] ([WarehouseId]);
                CREATE INDEX [IX_SalesOrders_Status] ON [dbo].[SalesOrders] ([Status]);
                CREATE INDEX [IX_SalesOrders_OwnerId] ON [dbo].[SalesOrders] ([OwnerId]);
            END
            IF OBJECT_ID(N'[dbo].[SalesOrderLines]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SalesOrderLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesOrderLines] PRIMARY KEY,
                    [ProductId] int NULL CONSTRAINT [FK_SalesOrderLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Description] nvarchar(300) NOT NULL,
                    [Unit] nvarchar(30) NULL,
                    [Quantity] decimal(18,2) NOT NULL,
                    [UnitPrice] decimal(18,0) NOT NULL,
                    [LineTotal] decimal(18,0) NOT NULL,
                    [SortOrder] int NOT NULL,
                    [SalesOrderId] int NOT NULL CONSTRAINT [FK_SalesOrderLines_SalesOrders_SalesOrderId] REFERENCES [dbo].[SalesOrders] ([Id]),
                    [IsStockItem] bit NOT NULL,
                    [DeliveredQty] decimal(18,2) NOT NULL,
                    [InvoicedQty] decimal(18,2) NOT NULL
                );
                CREATE INDEX [IX_SalesOrderLines_ProductId] ON [dbo].[SalesOrderLines] ([ProductId]);
                CREATE INDEX [IX_SalesOrderLines_SalesOrderId] ON [dbo].[SalesOrderLines] ([SalesOrderId]);
            END
            IF OBJECT_ID(N'[dbo].[Deliveries]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Deliveries] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Deliveries] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [SalesOrderId] int NOT NULL CONSTRAINT [FK_Deliveries_SalesOrders_SalesOrderId] REFERENCES [dbo].[SalesOrders] ([Id]),
                    [WarehouseId] int NOT NULL CONSTRAINT [FK_Deliveries_Warehouses_WarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [Status] int NOT NULL,
                    [PlannedDate] datetime2 NOT NULL,
                    [ShippedAt] datetime2 NULL,
                    [DeliveredAt] datetime2 NULL,
                    [Carrier] nvarchar(100) NULL,
                    [TrackingNumber] nvarchar(100) NULL,
                    [ReceivedBy] nvarchar(100) NULL,
                    [Notes] nvarchar(500) NULL,
                    [ShippedById] int NULL,
                    [DeliveredById] int NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Deliveries_Number] ON [dbo].[Deliveries] ([Number]);
                CREATE INDEX [IX_Deliveries_SalesOrderId] ON [dbo].[Deliveries] ([SalesOrderId]);
                CREATE INDEX [IX_Deliveries_WarehouseId] ON [dbo].[Deliveries] ([WarehouseId]);
                CREATE INDEX [IX_Deliveries_Status] ON [dbo].[Deliveries] ([Status]);
            END
            IF OBJECT_ID(N'[dbo].[DeliveryLines]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[DeliveryLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DeliveryLines] PRIMARY KEY,
                    [DeliveryId] int NOT NULL CONSTRAINT [FK_DeliveryLines_Deliveries_DeliveryId] REFERENCES [dbo].[Deliveries] ([Id]),
                    [SalesOrderLineId] int NOT NULL CONSTRAINT [FK_DeliveryLines_SalesOrderLines_SalesOrderLineId] REFERENCES [dbo].[SalesOrderLines] ([Id]),
                    [Quantity] decimal(18,2) NOT NULL
                );
                CREATE INDEX [IX_DeliveryLines_DeliveryId] ON [dbo].[DeliveryLines] ([DeliveryId]);
                CREATE INDEX [IX_DeliveryLines_SalesOrderLineId] ON [dbo].[DeliveryLines] ([SalesOrderLineId]);
            END
            IF OBJECT_ID(N'[dbo].[StockDocuments]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[StockDocuments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockDocuments] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [Kind] int NOT NULL,
                    [WarehouseId] int NOT NULL CONSTRAINT [FK_StockDocuments_Warehouses_WarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [ToWarehouseId] int NULL CONSTRAINT [FK_StockDocuments_Warehouses_ToWarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [DocDate] datetime2 NOT NULL,
                    [Partner] nvarchar(200) NULL,
                    [Notes] nvarchar(500) NULL,
                    [IsCancelled] bit NOT NULL,
                    [CancelledAt] datetime2 NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_StockDocuments_Number] ON [dbo].[StockDocuments] ([Number]);
                CREATE INDEX [IX_StockDocuments_WarehouseId] ON [dbo].[StockDocuments] ([WarehouseId]);
                CREATE INDEX [IX_StockDocuments_ToWarehouseId] ON [dbo].[StockDocuments] ([ToWarehouseId]);
            END
            IF OBJECT_ID(N'[dbo].[StockDocumentLines]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[StockDocumentLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockDocumentLines] PRIMARY KEY,
                    [StockDocumentId] int NOT NULL CONSTRAINT [FK_StockDocumentLines_StockDocuments_StockDocumentId] REFERENCES [dbo].[StockDocuments] ([Id]),
                    [ProductId] int NOT NULL CONSTRAINT [FK_StockDocumentLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Quantity] decimal(18,2) NOT NULL,
                    [CountedQty] decimal(18,2) NULL,
                    [UnitCost] decimal(18,0) NULL
                );
                CREATE INDEX [IX_StockDocumentLines_StockDocumentId] ON [dbo].[StockDocumentLines] ([StockDocumentId]);
                CREATE INDEX [IX_StockDocumentLines_ProductId] ON [dbo].[StockDocumentLines] ([ProductId]);
            END
            IF OBJECT_ID(N'[dbo].[StockMovements]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[StockMovements] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StockMovements] PRIMARY KEY,
                    [WarehouseId] int NOT NULL CONSTRAINT [FK_StockMovements_Warehouses_WarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [ProductId] int NOT NULL CONSTRAINT [FK_StockMovements_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Quantity] decimal(18,2) NOT NULL,
                    [Kind] int NOT NULL,
                    [MoveDate] datetime2 NOT NULL,
                    [StockDocumentId] int NULL,
                    [DeliveryId] int NULL,
                    [Note] nvarchar(300) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE INDEX [IX_StockMovements_ProductId_WarehouseId] ON [dbo].[StockMovements] ([ProductId], [WarehouseId]);
                CREATE INDEX [IX_StockMovements_WarehouseId] ON [dbo].[StockMovements] ([WarehouseId]);
                CREATE INDEX [IX_StockMovements_DeliveryId] ON [dbo].[StockMovements] ([DeliveryId]);
                CREATE INDEX [IX_StockMovements_StockDocumentId] ON [dbo].[StockMovements] ([StockDocumentId]);
            END
            """;

        // ---------- Mua hàng & nhà cung cấp, hàng trả nhập kho ----------
        yield return """
            IF COL_LENGTH(N'dbo.StockDocuments', N'PurchaseOrderId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[StockDocuments] ADD [PurchaseOrderId] int NULL, [ComplaintId] int NULL;
                EXEC(N'CREATE INDEX [IX_StockDocuments_PurchaseOrderId] ON [dbo].[StockDocuments] ([PurchaseOrderId]); CREATE INDEX [IX_StockDocuments_ComplaintId] ON [dbo].[StockDocuments] ([ComplaintId]);');
            END
            IF COL_LENGTH(N'dbo.StockDocumentLines', N'PurchaseOrderLineId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[StockDocumentLines] ADD [PurchaseOrderLineId] int NULL, [ComplaintLineId] int NULL;
                EXEC(N'CREATE INDEX [IX_StockDocumentLines_PurchaseOrderLineId] ON [dbo].[StockDocumentLines] ([PurchaseOrderLineId]); CREATE INDEX [IX_StockDocumentLines_ComplaintLineId] ON [dbo].[StockDocumentLines] ([ComplaintLineId]);');
            END
            IF OBJECT_ID(N'[dbo].[Suppliers]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[Suppliers] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Suppliers] PRIMARY KEY,
                    [Code] nvarchar(20) NOT NULL,
                    [Name] nvarchar(200) NOT NULL,
                    [TaxCode] nvarchar(20) NULL,
                    [ContactName] nvarchar(100) NULL,
                    [Phone] nvarchar(30) NULL,
                    [Email] nvarchar(150) NULL,
                    [Address] nvarchar(300) NULL,
                    [BankAccount] nvarchar(200) NULL,
                    [PaymentTermDays] int NOT NULL,
                    [Notes] nvarchar(1000) NULL,
                    [IsActive] bit NOT NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_Suppliers_Code] ON [dbo].[Suppliers] ([Code]);
            END
            IF OBJECT_ID(N'[dbo].[PurchaseOrders]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[PurchaseOrders] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PurchaseOrders] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [SupplierId] int NOT NULL CONSTRAINT [FK_PurchaseOrders_Suppliers_SupplierId] REFERENCES [dbo].[Suppliers] ([Id]),
                    [OrderDate] datetime2 NOT NULL,
                    [ExpectedDate] datetime2 NULL,
                    [WarehouseId] int NOT NULL CONSTRAINT [FK_PurchaseOrders_Warehouses_WarehouseId] REFERENCES [dbo].[Warehouses] ([Id]),
                    [Status] int NOT NULL,
                    [VatPercent] decimal(5,2) NOT NULL,
                    [SubTotal] decimal(18,0) NOT NULL,
                    [VatAmount] decimal(18,0) NOT NULL,
                    [Total] decimal(18,0) NOT NULL,
                    [SupplierInvoiceNo] nvarchar(50) NULL,
                    [OwnerId] int NULL CONSTRAINT [FK_PurchaseOrders_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                    [Notes] nvarchar(1000) NULL,
                    [RejectReason] nvarchar(500) NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [OrderedAt] datetime2 NULL,
                    [ClosedAt] datetime2 NULL
                );
                CREATE UNIQUE INDEX [IX_PurchaseOrders_Number] ON [dbo].[PurchaseOrders] ([Number]);
                CREATE INDEX [IX_PurchaseOrders_SupplierId] ON [dbo].[PurchaseOrders] ([SupplierId]);
                CREATE INDEX [IX_PurchaseOrders_WarehouseId] ON [dbo].[PurchaseOrders] ([WarehouseId]);
                CREATE INDEX [IX_PurchaseOrders_OwnerId] ON [dbo].[PurchaseOrders] ([OwnerId]);
                CREATE INDEX [IX_PurchaseOrders_Status] ON [dbo].[PurchaseOrders] ([Status]);
            END
            IF OBJECT_ID(N'[dbo].[PurchaseOrderLines]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[PurchaseOrderLines] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_PurchaseOrderLines] PRIMARY KEY,
                    [PurchaseOrderId] int NOT NULL CONSTRAINT [FK_PurchaseOrderLines_PurchaseOrders_PurchaseOrderId] REFERENCES [dbo].[PurchaseOrders] ([Id]),
                    [ProductId] int NOT NULL CONSTRAINT [FK_PurchaseOrderLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                    [Description] nvarchar(300) NOT NULL,
                    [Unit] nvarchar(30) NULL,
                    [Quantity] decimal(18,2) NOT NULL,
                    [UnitPrice] decimal(18,0) NOT NULL,
                    [LineTotal] decimal(18,0) NOT NULL,
                    [ReceivedQty] decimal(18,2) NOT NULL,
                    [SortOrder] int NOT NULL
                );
                CREATE INDEX [IX_PurchaseOrderLines_PurchaseOrderId] ON [dbo].[PurchaseOrderLines] ([PurchaseOrderId]);
                CREATE INDEX [IX_PurchaseOrderLines_ProductId] ON [dbo].[PurchaseOrderLines] ([ProductId]);
            END
            IF OBJECT_ID(N'[dbo].[SupplierPayments]', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[SupplierPayments] (
                    [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SupplierPayments] PRIMARY KEY,
                    [Number] nvarchar(30) NOT NULL,
                    [SupplierId] int NOT NULL CONSTRAINT [FK_SupplierPayments_Suppliers_SupplierId] REFERENCES [dbo].[Suppliers] ([Id]),
                    [PurchaseOrderId] int NULL,
                    [PaymentDate] datetime2 NOT NULL,
                    [Amount] decimal(18,0) NOT NULL,
                    [Method] nvarchar(100) NULL,
                    [Reference] nvarchar(100) NULL,
                    [Notes] nvarchar(500) NULL,
                    [CreatedById] int NULL,
                    [CreatedAt] datetime2 NOT NULL
                );
                CREATE UNIQUE INDEX [IX_SupplierPayments_Number] ON [dbo].[SupplierPayments] ([Number]);
                CREATE INDEX [IX_SupplierPayments_SupplierId] ON [dbo].[SupplierPayments] ([SupplierId]);
                CREATE INDEX [IX_SupplierPayments_PurchaseOrderId] ON [dbo].[SupplierPayments] ([PurchaseOrderId]);
            END
            """;

        // ---------- Trả hàng nhà cung cấp, giá vốn chốt trên hoá đơn ----------
        yield return """
            IF COL_LENGTH(N'dbo.StockDocuments', N'SupplierId') IS NULL
            BEGIN
                ALTER TABLE [dbo].[StockDocuments] ADD [SupplierId] int NULL, [ReturnValue] decimal(18,0) NULL;
                EXEC(N'CREATE INDEX [IX_StockDocuments_SupplierId] ON [dbo].[StockDocuments] ([SupplierId])');
            END
            IF COL_LENGTH(N'dbo.InvoiceLines', N'UnitCost') IS NULL
                ALTER TABLE [dbo].[InvoiceLines] ADD [UnitCost] decimal(18,0) NULL;
            """;
    }

    private static readonly string[] Steps =
    {
        // ---------- Danh mục dùng chung ----------
        """
        IF OBJECT_ID(N'[dbo].[CatalogItems]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[CatalogItems] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CatalogItems] PRIMARY KEY,
                [Group] int NOT NULL,
                [Code] nvarchar(30) NULL,
                [Name] nvarchar(200) NOT NULL,
                [NameEn] nvarchar(200) NULL,
                [SortOrder] int NOT NULL,
                [IsActive] bit NOT NULL
            );
            CREATE UNIQUE INDEX [IX_CatalogItems_Group_Name] ON [dbo].[CatalogItems] ([Group], [Name]);
        END
        """,

        // ---------- Phương án kinh doanh ----------
        """
        IF OBJECT_ID(N'[dbo].[BusinessPlans]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[BusinessPlans] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_BusinessPlans] PRIMARY KEY,
                [Number] nvarchar(30) NOT NULL,
                [Title] nvarchar(200) NOT NULL,
                [CustomerId] int NOT NULL CONSTRAINT [FK_BusinessPlans_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [OpportunityId] int NULL CONSTRAINT [FK_BusinessPlans_Opportunities_OpportunityId] REFERENCES [dbo].[Opportunities] ([Id]),
                [QuoteId] int NULL CONSTRAINT [FK_BusinessPlans_Quotes_QuoteId] REFERENCES [dbo].[Quotes] ([Id]),
                [PlanDate] datetime2 NOT NULL,
                [Status] int NOT NULL,
                [Revenue] decimal(18,0) NOT NULL,
                [CostOfGoods] decimal(18,0) NOT NULL,
                [OtherCosts] decimal(18,0) NOT NULL,
                [Profit] decimal(18,0) NOT NULL,
                [MarginPercent] decimal(9,2) NOT NULL,
                [Notes] nvarchar(2000) NULL,
                [OwnerId] int NULL CONSTRAINT [FK_BusinessPlans_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [SubmittedAt] datetime2 NULL,
                [ApprovedById] int NULL CONSTRAINT [FK_BusinessPlans_Users_ApprovedById] REFERENCES [dbo].[Users] ([Id]),
                [ApprovedAt] datetime2 NULL,
                [ApprovalNote] nvarchar(1000) NULL,
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL
            );
            CREATE UNIQUE INDEX [IX_BusinessPlans_Number] ON [dbo].[BusinessPlans] ([Number]);
            CREATE INDEX [IX_BusinessPlans_Status] ON [dbo].[BusinessPlans] ([Status]);
            CREATE INDEX [IX_BusinessPlans_CustomerId] ON [dbo].[BusinessPlans] ([CustomerId]);
            CREATE INDEX [IX_BusinessPlans_OpportunityId] ON [dbo].[BusinessPlans] ([OpportunityId]);
            CREATE INDEX [IX_BusinessPlans_QuoteId] ON [dbo].[BusinessPlans] ([QuoteId]);
            CREATE INDEX [IX_BusinessPlans_OwnerId] ON [dbo].[BusinessPlans] ([OwnerId]);
            CREATE INDEX [IX_BusinessPlans_ApprovedById] ON [dbo].[BusinessPlans] ([ApprovedById]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[BusinessPlanLines]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[BusinessPlanLines] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_BusinessPlanLines] PRIMARY KEY,
                [BusinessPlanId] int NOT NULL CONSTRAINT [FK_BusinessPlanLines_BusinessPlans_BusinessPlanId] REFERENCES [dbo].[BusinessPlans] ([Id]),
                [ProductId] int NULL CONSTRAINT [FK_BusinessPlanLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                [Description] nvarchar(300) NOT NULL,
                [Unit] nvarchar(30) NULL,
                [Quantity] decimal(18,2) NOT NULL,
                [CostPrice] decimal(18,0) NOT NULL,
                [SalePrice] decimal(18,0) NOT NULL,
                [CostTotal] decimal(18,0) NOT NULL,
                [SaleTotal] decimal(18,0) NOT NULL,
                [SortOrder] int NOT NULL
            );
            CREATE INDEX [IX_BusinessPlanLines_BusinessPlanId] ON [dbo].[BusinessPlanLines] ([BusinessPlanId]);
            CREATE INDEX [IX_BusinessPlanLines_ProductId] ON [dbo].[BusinessPlanLines] ([ProductId]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[BusinessPlanCosts]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[BusinessPlanCosts] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_BusinessPlanCosts] PRIMARY KEY,
                [BusinessPlanId] int NOT NULL CONSTRAINT [FK_BusinessPlanCosts_BusinessPlans_BusinessPlanId] REFERENCES [dbo].[BusinessPlans] ([Id]),
                [Category] nvarchar(200) NOT NULL,
                [Description] nvarchar(300) NULL,
                [Amount] decimal(18,0) NOT NULL,
                [SortOrder] int NOT NULL
            );
            CREATE INDEX [IX_BusinessPlanCosts_BusinessPlanId] ON [dbo].[BusinessPlanCosts] ([BusinessPlanId]);
        END
        """,

        // ---------- Danh mục hàng hoá: bổ sung cột cho Products ----------
        """
        IF COL_LENGTH(N'dbo.Products', N'Type') IS NULL
        BEGIN
            ALTER TABLE [dbo].[Products] ADD
                [Type] int NOT NULL CONSTRAINT [DF_Products_Type] DEFAULT 1,
                [CostPrice] decimal(18,0) NOT NULL CONSTRAINT [DF_Products_CostPrice] DEFAULT 0,
                [VatPercent] decimal(5,2) NOT NULL CONSTRAINT [DF_Products_VatPercent] DEFAULT 10,
                [Brand] nvarchar(100) NULL,
                [Origin] nvarchar(100) NULL,
                [WarrantyMonths] int NULL,
                [Specification] nvarchar(1000) NULL;
            -- Hàng đang thuộc nhóm "Dịch vụ" → loại Dịch vụ
            EXEC(N'UPDATE [dbo].[Products] SET [Type] = 2 WHERE [Category] = N''Dịch vụ''');
        END
        """,

        // ---------- Hợp đồng ----------
        """
        IF OBJECT_ID(N'[dbo].[Contracts]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Contracts] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Contracts] PRIMARY KEY,
                [Number] nvarchar(30) NOT NULL,
                [Title] nvarchar(200) NOT NULL,
                [CustomerId] int NOT NULL CONSTRAINT [FK_Contracts_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [ContactId] int NULL CONSTRAINT [FK_Contracts_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                [OpportunityId] int NULL CONSTRAINT [FK_Contracts_Opportunities_OpportunityId] REFERENCES [dbo].[Opportunities] ([Id]),
                [QuoteId] int NULL CONSTRAINT [FK_Contracts_Quotes_QuoteId] REFERENCES [dbo].[Quotes] ([Id]),
                [BusinessPlanId] int NULL CONSTRAINT [FK_Contracts_BusinessPlans_BusinessPlanId] REFERENCES [dbo].[BusinessPlans] ([Id]),
                [SignDate] datetime2 NULL,
                [StartDate] datetime2 NULL,
                [EndDate] datetime2 NULL,
                [Status] int NOT NULL,
                [VatPercent] decimal(5,2) NOT NULL,
                [SubTotal] decimal(18,0) NOT NULL,
                [VatAmount] decimal(18,0) NOT NULL,
                [Total] decimal(18,0) NOT NULL,
                [PaymentTerms] nvarchar(2000) NULL,
                [Notes] nvarchar(2000) NULL,
                [OwnerId] int NULL CONSTRAINT [FK_Contracts_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL
            );
            CREATE UNIQUE INDEX [IX_Contracts_Number] ON [dbo].[Contracts] ([Number]);
            CREATE INDEX [IX_Contracts_Status] ON [dbo].[Contracts] ([Status]);
            CREATE INDEX [IX_Contracts_CustomerId] ON [dbo].[Contracts] ([CustomerId]);
            CREATE INDEX [IX_Contracts_ContactId] ON [dbo].[Contracts] ([ContactId]);
            CREATE INDEX [IX_Contracts_OpportunityId] ON [dbo].[Contracts] ([OpportunityId]);
            CREATE INDEX [IX_Contracts_QuoteId] ON [dbo].[Contracts] ([QuoteId]);
            CREATE INDEX [IX_Contracts_BusinessPlanId] ON [dbo].[Contracts] ([BusinessPlanId]);
            CREATE INDEX [IX_Contracts_OwnerId] ON [dbo].[Contracts] ([OwnerId]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[ContractLines]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[ContractLines] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ContractLines] PRIMARY KEY,
                [ContractId] int NOT NULL CONSTRAINT [FK_ContractLines_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                [ProductId] int NULL CONSTRAINT [FK_ContractLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                [Description] nvarchar(300) NOT NULL,
                [Unit] nvarchar(30) NULL,
                [Quantity] decimal(18,2) NOT NULL,
                [UnitPrice] decimal(18,0) NOT NULL,
                [LineTotal] decimal(18,0) NOT NULL,
                [SortOrder] int NOT NULL
            );
            CREATE INDEX [IX_ContractLines_ContractId] ON [dbo].[ContractLines] ([ContractId]);
            CREATE INDEX [IX_ContractLines_ProductId] ON [dbo].[ContractLines] ([ProductId]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[ContractMilestones]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[ContractMilestones] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ContractMilestones] PRIMARY KEY,
                [ContractId] int NOT NULL CONSTRAINT [FK_ContractMilestones_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                [Name] nvarchar(200) NOT NULL,
                [Percent] decimal(5,2) NOT NULL,
                [Amount] decimal(18,0) NOT NULL,
                [DueDate] datetime2 NULL,
                [Condition] nvarchar(300) NULL,
                [SortOrder] int NOT NULL
            );
            CREATE INDEX [IX_ContractMilestones_ContractId] ON [dbo].[ContractMilestones] ([ContractId]);
        END
        """,

        // ---------- Hoá đơn ----------
        """
        IF OBJECT_ID(N'[dbo].[Invoices]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Invoices] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Invoices] PRIMARY KEY,
                [Symbol] nvarchar(20) NOT NULL,
                [Number] nvarchar(20) NOT NULL,
                [InvoiceDate] datetime2 NOT NULL,
                [DueDate] datetime2 NULL,
                [CustomerId] int NOT NULL CONSTRAINT [FK_Invoices_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [ContractId] int NULL CONSTRAINT [FK_Invoices_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                [MilestoneId] int NULL CONSTRAINT [FK_Invoices_ContractMilestones_MilestoneId] REFERENCES [dbo].[ContractMilestones] ([Id]),
                [Status] int NOT NULL,
                [VatPercent] decimal(5,2) NOT NULL,
                [SubTotal] decimal(18,0) NOT NULL,
                [VatAmount] decimal(18,0) NOT NULL,
                [Total] decimal(18,0) NOT NULL,
                [PaidAmount] decimal(18,0) NOT NULL,
                [Notes] nvarchar(1000) NULL,
                [OwnerId] int NULL CONSTRAINT [FK_Invoices_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL,
                [IssuedAt] datetime2 NULL
            );
            CREATE UNIQUE INDEX [IX_Invoices_Symbol_Number] ON [dbo].[Invoices] ([Symbol], [Number]);
            CREATE INDEX [IX_Invoices_Status] ON [dbo].[Invoices] ([Status]);
            CREATE INDEX [IX_Invoices_CustomerId] ON [dbo].[Invoices] ([CustomerId]);
            CREATE INDEX [IX_Invoices_ContractId] ON [dbo].[Invoices] ([ContractId]);
            CREATE INDEX [IX_Invoices_MilestoneId] ON [dbo].[Invoices] ([MilestoneId]);
            CREATE INDEX [IX_Invoices_OwnerId] ON [dbo].[Invoices] ([OwnerId]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[InvoiceLines]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[InvoiceLines] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_InvoiceLines] PRIMARY KEY,
                [InvoiceId] int NOT NULL CONSTRAINT [FK_InvoiceLines_Invoices_InvoiceId] REFERENCES [dbo].[Invoices] ([Id]),
                [ProductId] int NULL CONSTRAINT [FK_InvoiceLines_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                [Description] nvarchar(300) NOT NULL,
                [Unit] nvarchar(30) NULL,
                [Quantity] decimal(18,2) NOT NULL,
                [UnitPrice] decimal(18,0) NOT NULL,
                [LineTotal] decimal(18,0) NOT NULL,
                [SortOrder] int NOT NULL
            );
            CREATE INDEX [IX_InvoiceLines_InvoiceId] ON [dbo].[InvoiceLines] ([InvoiceId]);
            CREATE INDEX [IX_InvoiceLines_ProductId] ON [dbo].[InvoiceLines] ([ProductId]);
        END
        """,

        // ---------- Thanh toán ----------
        """
        IF OBJECT_ID(N'[dbo].[Payments]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Payments] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Payments] PRIMARY KEY,
                [Number] nvarchar(30) NOT NULL,
                [PaymentDate] datetime2 NOT NULL,
                [CustomerId] int NOT NULL CONSTRAINT [FK_Payments_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [ContractId] int NULL CONSTRAINT [FK_Payments_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                [InvoiceId] int NULL CONSTRAINT [FK_Payments_Invoices_InvoiceId] REFERENCES [dbo].[Invoices] ([Id]),
                [Amount] decimal(18,0) NOT NULL,
                [Method] nvarchar(100) NOT NULL,
                [Reference] nvarchar(100) NULL,
                [Notes] nvarchar(500) NULL,
                [OwnerId] int NULL CONSTRAINT [FK_Payments_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL
            );
            CREATE UNIQUE INDEX [IX_Payments_Number] ON [dbo].[Payments] ([Number]);
            CREATE INDEX [IX_Payments_CustomerId] ON [dbo].[Payments] ([CustomerId]);
            CREATE INDEX [IX_Payments_ContractId] ON [dbo].[Payments] ([ContractId]);
            CREATE INDEX [IX_Payments_InvoiceId] ON [dbo].[Payments] ([InvoiceId]);
            CREATE INDEX [IX_Payments_OwnerId] ON [dbo].[Payments] ([OwnerId]);
        END
        """,

        // ---------- File đính kèm ----------
        """
        IF OBJECT_ID(N'[dbo].[Attachments]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Attachments] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Attachments] PRIMARY KEY,
                [TargetType] int NOT NULL,
                [TargetId] int NOT NULL,
                [FileName] nvarchar(255) NOT NULL,
                [ContentType] nvarchar(100) NOT NULL,
                [Size] bigint NOT NULL,
                [StoragePath] nvarchar(300) NOT NULL,
                [Note] nvarchar(300) NULL,
                [UploadedById] int NULL CONSTRAINT [FK_Attachments_Users_UploadedById] REFERENCES [dbo].[Users] ([Id]),
                [UploadedAt] datetime2 NOT NULL
            );
            CREATE INDEX [IX_Attachments_TargetType_TargetId] ON [dbo].[Attachments] ([TargetType], [TargetId]);
            CREATE INDEX [IX_Attachments_UploadedById] ON [dbo].[Attachments] ([UploadedById]);
        END
        """,

        // ---------- Chỉ tiêu KPI bán hàng ----------
        """
        IF OBJECT_ID(N'[dbo].[SalesTargets]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[SalesTargets] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_SalesTargets] PRIMARY KEY,
                [UserId] int NOT NULL CONSTRAINT [FK_SalesTargets_Users_UserId] REFERENCES [dbo].[Users] ([Id]),
                [Year] int NOT NULL,
                [Month] int NOT NULL,
                [Revenue] decimal(18,0) NOT NULL,
                [Collection] decimal(18,0) NOT NULL,
                [Contracts] int NOT NULL,
                [NewCustomers] int NOT NULL,
                [Activities] int NOT NULL,
                [UpdatedById] int NULL,
                [UpdatedAt] datetime2 NOT NULL
            );
            CREATE UNIQUE INDEX [IX_SalesTargets_UserId_Year_Month] ON [dbo].[SalesTargets] ([UserId], [Year], [Month]);
        END
        """,

        // ---------- Tiếp thị khách hàng: chiến dịch + đối tượng ----------
        """
        IF OBJECT_ID(N'[dbo].[Campaigns]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Campaigns] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Campaigns] PRIMARY KEY,
                [Code] nvarchar(30) NOT NULL,
                [Name] nvarchar(200) NOT NULL,
                [Channel] int NOT NULL,
                [Status] int NOT NULL,
                [StartDate] datetime2 NOT NULL,
                [EndDate] datetime2 NULL,
                [Budget] decimal(18,0) NOT NULL,
                [ActualCost] decimal(18,0) NOT NULL,
                [ExpectedRevenue] decimal(18,0) NOT NULL,
                [TargetLeads] int NULL,
                [Objective] nvarchar(1000) NULL,
                [Message] nvarchar(4000) NULL,
                [OwnerId] int NULL CONSTRAINT [FK_Campaigns_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL
            );
            CREATE UNIQUE INDEX [IX_Campaigns_Code] ON [dbo].[Campaigns] ([Code]);
            CREATE INDEX [IX_Campaigns_Status] ON [dbo].[Campaigns] ([Status]);
            CREATE INDEX [IX_Campaigns_OwnerId] ON [dbo].[Campaigns] ([OwnerId]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[CampaignMembers]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[CampaignMembers] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CampaignMembers] PRIMARY KEY,
                [CampaignId] int NOT NULL CONSTRAINT [FK_CampaignMembers_Campaigns_CampaignId] REFERENCES [dbo].[Campaigns] ([Id]),
                [CustomerId] int NULL CONSTRAINT [FK_CampaignMembers_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [ContactId] int NULL CONSTRAINT [FK_CampaignMembers_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                [LeadId] int NULL CONSTRAINT [FK_CampaignMembers_Leads_LeadId] REFERENCES [dbo].[Leads] ([Id]),
                [FullName] nvarchar(150) NOT NULL,
                [Company] nvarchar(200) NULL,
                [Email] nvarchar(150) NULL,
                [Phone] nvarchar(20) NULL,
                [Status] int NOT NULL,
                [LastContactAt] datetime2 NULL,
                [Note] nvarchar(500) NULL,
                [AddedAt] datetime2 NOT NULL
            );
            CREATE INDEX [IX_CampaignMembers_CampaignId_Status] ON [dbo].[CampaignMembers] ([CampaignId], [Status]);
            CREATE INDEX [IX_CampaignMembers_CustomerId] ON [dbo].[CampaignMembers] ([CustomerId]);
            CREATE INDEX [IX_CampaignMembers_ContactId] ON [dbo].[CampaignMembers] ([ContactId]);
            CREATE INDEX [IX_CampaignMembers_LeadId] ON [dbo].[CampaignMembers] ([LeadId]);
        END
        """,
        // Gắn lead / cơ hội với chiến dịch mang lại (đo hiệu quả, ROI)
        """
        IF COL_LENGTH(N'dbo.Leads', N'CampaignId') IS NULL
        BEGIN
            ALTER TABLE [dbo].[Leads] ADD [CampaignId] int NULL
                CONSTRAINT [FK_Leads_Campaigns_CampaignId] REFERENCES [dbo].[Campaigns] ([Id]);
            EXEC(N'CREATE INDEX [IX_Leads_CampaignId] ON [dbo].[Leads] ([CampaignId])');
        END
        """,
        """
        IF COL_LENGTH(N'dbo.Opportunities', N'CampaignId') IS NULL
        BEGIN
            ALTER TABLE [dbo].[Opportunities] ADD [CampaignId] int NULL
                CONSTRAINT [FK_Opportunities_Campaigns_CampaignId] REFERENCES [dbo].[Campaigns] ([Id]);
            EXEC(N'CREATE INDEX [IX_Opportunities_CampaignId] ON [dbo].[Opportunities] ([CampaignId])');
        END
        """,

        // ---------- Chăm sóc khách hàng: phiếu hỗ trợ ----------
        """
        IF OBJECT_ID(N'[dbo].[Tickets]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Tickets] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_Tickets] PRIMARY KEY,
                [Number] nvarchar(30) NOT NULL,
                [Subject] nvarchar(200) NOT NULL,
                [Description] nvarchar(4000) NULL,
                [CustomerId] int NOT NULL CONSTRAINT [FK_Tickets_Customers_CustomerId] REFERENCES [dbo].[Customers] ([Id]),
                [ContactId] int NULL CONSTRAINT [FK_Tickets_Contacts_ContactId] REFERENCES [dbo].[Contacts] ([Id]),
                [ContractId] int NULL CONSTRAINT [FK_Tickets_Contracts_ContractId] REFERENCES [dbo].[Contracts] ([Id]),
                [ProductId] int NULL CONSTRAINT [FK_Tickets_Products_ProductId] REFERENCES [dbo].[Products] ([Id]),
                [Channel] int NOT NULL,
                [Category] nvarchar(200) NULL,
                [Priority] int NOT NULL,
                [Status] int NOT NULL,
                [OwnerId] int NULL CONSTRAINT [FK_Tickets_Users_OwnerId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedById] int NULL CONSTRAINT [FK_Tickets_Users_CreatedById] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL,
                [ResponseDueAt] datetime2 NOT NULL,
                [ResolveDueAt] datetime2 NOT NULL,
                [FirstResponseAt] datetime2 NULL,
                [ResolvedAt] datetime2 NULL,
                [ClosedAt] datetime2 NULL,
                [Resolution] nvarchar(2000) NULL,
                [SatisfactionScore] int NULL,
                [SatisfactionComment] nvarchar(500) NULL
            );
            CREATE UNIQUE INDEX [IX_Tickets_Number] ON [dbo].[Tickets] ([Number]);
            CREATE INDEX [IX_Tickets_Status_OwnerId] ON [dbo].[Tickets] ([Status], [OwnerId]);
            CREATE INDEX [IX_Tickets_CustomerId] ON [dbo].[Tickets] ([CustomerId]);
            CREATE INDEX [IX_Tickets_ContactId] ON [dbo].[Tickets] ([ContactId]);
            CREATE INDEX [IX_Tickets_ContractId] ON [dbo].[Tickets] ([ContractId]);
            CREATE INDEX [IX_Tickets_ProductId] ON [dbo].[Tickets] ([ProductId]);
            CREATE INDEX [IX_Tickets_OwnerId] ON [dbo].[Tickets] ([OwnerId]);
            CREATE INDEX [IX_Tickets_CreatedById] ON [dbo].[Tickets] ([CreatedById]);
        END
        """,
        """
        IF OBJECT_ID(N'[dbo].[TicketComments]', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[TicketComments] (
                [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TicketComments] PRIMARY KEY,
                [TicketId] int NOT NULL CONSTRAINT [FK_TicketComments_Tickets_TicketId] REFERENCES [dbo].[Tickets] ([Id]),
                [Body] nvarchar(4000) NOT NULL,
                [IsInternal] bit NOT NULL,
                [IsSystem] bit NOT NULL,
                [AuthorId] int NULL CONSTRAINT [FK_TicketComments_Users_AuthorId] REFERENCES [dbo].[Users] ([Id]),
                [CreatedAt] datetime2 NOT NULL
            );
            CREATE INDEX [IX_TicketComments_TicketId] ON [dbo].[TicketComments] ([TicketId]);
            CREATE INDEX [IX_TicketComments_AuthorId] ON [dbo].[TicketComments] ([AuthorId]);
        END
        """,
        """
        IF COL_LENGTH(N'dbo.Activities', N'TicketId') IS NULL
        BEGIN
            ALTER TABLE [dbo].[Activities] ADD
                [TicketId] int NULL CONSTRAINT [FK_Activities_Tickets_TicketId] REFERENCES [dbo].[Tickets] ([Id]),
                [IsTicketMain] bit NOT NULL CONSTRAINT [DF_Activities_IsTicketMain] DEFAULT 0;
            EXEC(N'CREATE INDEX [IX_Activities_TicketId] ON [dbo].[Activities] ([TicketId])');
        END
        """,
    };
}
