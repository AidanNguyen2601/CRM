using System.Security.Claims;
using CRM.Web.Data;
using CRM.Web.Infrastructure;
using CRM.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CRM.Web.Tests;

/// <summary>
/// DB InMemory riêng cho từng test, dựng qua DI giống ứng dụng (dịch vụ thật, không giả lập).
/// Dữ liệu chung: đơn vị gốc, 1 quản trị, 1 quản lý, 2 nhân viên KD, 1 khách hàng.
/// Lưu ý: InMemory không chạy được câu lệnh SQL thô / ExecuteUpdate / giao dịch – các hàm dùng chúng cần kiểm thử trên SQL Server.
/// </summary>
public sealed class TestDb : IDisposable
{
    public const int Admin = 1, Manager = 2, Sales1 = 3, Sales2 = 4, CustomerId = 100;
    private readonly ServiceProvider _root;
    private readonly IServiceScope _scope;
    public IServiceProvider Services => _scope.ServiceProvider;
    public CrmDbContext Db => Services.GetRequiredService<CrmDbContext>();
    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public TestDb()
    {
        var name = Guid.NewGuid().ToString();
        var sc = new ServiceCollection();
        sc.AddMemoryCache();
        sc.AddLogging();
        sc.AddDbContext<CrmDbContext>(o => o.UseInMemoryDatabase(name));
        sc.AddSingleton<BranchDirectory>();
        sc.AddScoped<SettingsStore>();
        sc.AddScoped<NotificationService>();
        sc.AddScoped<VoucherService>();
        sc.AddScoped<LoyaltyService>();
        sc.AddScoped<ApprovalService>();
        sc.AddScoped<CreditService>();
        sc.AddScoped<ComplaintService>();
        sc.AddScoped<CareService>();
        sc.AddScoped<ExpenseService>();
        sc.AddScoped<CompetitorService>();
        sc.AddScoped<InventoryService>();
        sc.AddScoped<SalesOrderService>();
        sc.AddScoped<PurchaseService>();
        sc.AddScoped<CashFlowService>();
        _root = sc.BuildServiceProvider();
        _scope = _root.CreateScope();
        Seed();
    }

    private void Seed()
    {
        var db = Db;
        db.Branches.Add(new Branch { Id = 1, Code = "HQ", Name = "Công ty" });
        db.Users.AddRange(
            new AppUser { Id = Admin, Username = "admin", FullName = "Quản trị", Role = AppRoles.Admin, BranchId = 1 },
            new AppUser { Id = Manager, Username = "manager", FullName = "Quản lý", Role = AppRoles.Manager, BranchId = 1 },
            new AppUser { Id = Sales1, Username = "sales1", FullName = "NV 1", Role = AppRoles.Sales, BranchId = 1 },
            new AppUser { Id = Sales2, Username = "sales2", FullName = "NV 2", Role = AppRoles.Sales, BranchId = 1 });
        db.Customers.Add(new Customer { Id = CustomerId, Code = "KH0100", Name = "Công ty TNHH Thử Nghiệm", Type = CustomerType.Customer, OwnerId = Sales1, BranchId = 1 });
        db.SaveChanges();
    }

    public static ClaimsPrincipal User(int id, string role) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, "u" + id), new Claim(ClaimTypes.Role, role)
    }, "test"));

    public void Dispose() { _scope.Dispose(); _root.Dispose(); }
}
