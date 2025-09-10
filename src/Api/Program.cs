using Banking.Application.Accounts.Commands;
using Banking.Application.Accounts.Queries;
using Banking.Application.Common;
using Banking.Application.Statements.Queries;
using Banking.Application.Transactions.Commands;
using Banking.Application.Transactions.Queries;
using Banking.Domain.Services;
using Banking.Infrastructure.Payments;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Services;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using StackExchange.Redis;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// Serilog
builder.Host.UseSerilog((ctx, lc) => lc.ReadFrom.Configuration(ctx.Configuration));

// DB
builder.Services.AddDbContext<AppDbContext>(opts =>
{
    var cs = builder.Configuration.GetConnectionString("Default")!;
    opts.UseMySql(cs, ServerVersion.AutoDetect(cs));
});

// Identity
builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

// JWT
var key = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key missing");
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
    };
});

// MediatR + Domain services
builder.Services.AddMediatR(typeof(CreateAccountCommand).Assembly);
builder.Services.AddScoped<IBankingService, BankingService>();
builder.Services.AddScoped<IEncryptionService, AesEncryptionService>();
builder.Services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

// Redis
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration["Redis:Configuration"];
});
builder.Services.AddSingleton<ICacheService, CacheService>();

// Paystack
builder.Services.AddHttpClient<PaystackClient>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Seed roles & admin
using (var scope = app.Services.CreateScope())
{
    var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    foreach (var r in new[] { "Admin", "Teller", "Customer" })
        if (!await roleMgr.RoleExistsAsync(r)) await roleMgr.CreateAsync(new IdentityRole(r));

    var adminEmail = "admin@bank.local";
    var admin = await userMgr.FindByEmailAsync(adminEmail);
    if (admin == null)
    {
        admin = new ApplicationUser { UserName = adminEmail, Email = adminEmail, EmailConfirmed = true };
        await userMgr.CreateAsync(admin, "Admin@12345");
        await userMgr.AddToRoleAsync(admin, "Admin");
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();

// Minimal API endpoints
app.MapPost("/api/auth/register", async (UserManager<ApplicationUser> um, string email, string password) =>
{
    var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
    var res = await um.CreateAsync(user, password);
    if (!res.Succeeded) return Results.BadRequest(res.Errors);
    await um.AddToRoleAsync(user, "Customer");
    return Results.Ok();
});

app.MapPost("/api/accounts", async (IMediator mediator, string ownerUserId) =>
{
    var id = await mediator.Send(new CreateAccountCommand(ownerUserId));
    return Results.Ok(new { accountId = id });
}).RequireAuthorization(policy => policy.RequireRole("Admin", "Teller"));

app.MapGet("/api/accounts/{id:guid}", async (Guid id, IMediator mediator, ICacheService cache) =>
{
    var key = $"acct:{id}";
    var dto = await cache.GetOrSetAsync(key, () => mediator.Send(new GetAccountDetailsQuery(id)), TimeSpan.FromMinutes(2));
    return Results.Ok(dto);
}).RequireAuthorization();

app.MapGet("/api/accounts/{id:guid}/transactions", async (Guid id, int page, int pageSize, IMediator mediator) =>
{
    var list = await mediator.Send(new GetTransactionsQuery(id, page == 0 ? 1 : page, pageSize == 0 ? 50 : pageSize));
    return Results.Ok(list);
}).RequireAuthorization();

app.MapPost("/api/transactions/deposit", async (IMediator mediator, Guid accountId, decimal amount, string? reference) =>
{
    await mediator.Send(new DepositCommand(accountId, amount, reference));
    return Results.Ok();
}).RequireAuthorization(policy => policy.RequireRole("Admin", "Teller"));

app.MapPost("/api/transactions/withdraw", async (IMediator mediator, Guid accountId, decimal amount, string? reference) =>
{
    await mediator.Send(new WithdrawCommand(accountId, amount, reference));
    return Results.Ok();
}).RequireAuthorization(policy => policy.RequireRole("Admin", "Teller"));

app.MapPost("/api/transactions/transfer", async (IMediator mediator, Guid fromAccountId, Guid toAccountId, decimal amount, string? reference) =>
{
    await mediator.Send(new TransferCommand(fromAccountId, toAccountId, amount, reference));
    return Results.Ok();
}).RequireAuthorization(policy => policy.RequireRole("Admin", "Teller"));

app.MapGet("/api/statements/monthly", async (Guid accountId, int year, int month, IMediator mediator) =>
{
    var list = await mediator.Send(new GetMonthlyStatementQuery(accountId, year, month));
    return Results.Ok(list);
}).RequireAuthorization();

// Bonus: Paystack (initialize only as example; webhook omitted for brevity)
app.MapPost("/api/payments/deposit", async (PaystackClient client, string email, int amountKobo, string reference) =>
{
    var res = await client.InitializeTransactionAsync(email, amountKobo, reference);
    return Results.Ok(JsonSerializer.Deserialize<object>(res.RootElement.GetRawText()));
}).RequireAuthorization();

app.Run();
