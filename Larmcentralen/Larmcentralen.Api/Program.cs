using System.Text.Json.Serialization;
using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Larmcentralen.Infrastructure.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Anything that isn't a read needs the Admin role, see RequireAdminForWritesConvention.
builder.Services.AddControllers(o => o.Conventions.Add(new RequireAdminForWritesConvention()))
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection"))
        .AddInterceptors(new SqliteConnectionInterceptor()));

// Repositories
builder.Services.AddScoped<IAreaRepository, AreaRepository>();
builder.Services.AddScoped<IEquipmentRepository, EquipmentRepository>();
builder.Services.AddScoped<IAlarmRepository, AlarmRepository>();
builder.Services.AddScoped<ISolutionRepository, SolutionRepository>();
builder.Services.AddScoped<IAlarmCodeRepository, AlarmCodeRepository>();
builder.Services.AddScoped<ITrashRepository, TrashRepository>();
builder.Services.AddScoped<ISmsSettingsRepository, SmsSettingsRepository>();
builder.Services.AddScoped<IContactRepository, ContactRepository>();
builder.Services.AddScoped<IContactRoleRepository, ContactRoleRepository>();
builder.Services.AddScoped<IContactOrderRepository, ContactOrderRepository>();
builder.Services.AddScoped<IEquipmentTypeRepository, EquipmentTypeRepository>();
builder.Services.AddScoped<IAlarmEventRepository, AlarmEventRepository>();
builder.Services.AddScoped<IStatisticsRepository, StatisticsRepository>();

// Services
builder.Services.AddScoped<IAreaService, AreaService>();
builder.Services.AddScoped<IEquipmentService, EquipmentService>();
builder.Services.AddScoped<IAlarmService, AlarmService>();
builder.Services.AddScoped<ISolutionService, SolutionService>();
builder.Services.AddScoped<IAlarmCodeService, AlarmCodeService>();
builder.Services.AddScoped<ISyncService, SyncService>();
builder.Services.AddScoped<ITrashService, TrashService>();
builder.Services.AddScoped<ISmsSettingsService, SmsSettingsService>();
builder.Services.AddScoped<IContactService, ContactService>();
builder.Services.AddScoped<IContactOrderService, ContactOrderService>();
// Invented demo data for an empty test database (--seed-demo, see scripts/demo.ps1). Never in Production.
builder.Services.AddScoped<DemoSeeder>();
builder.Services.AddScoped<IEquipmentTypeService, EquipmentTypeService>();
builder.Services.AddScoped<IAlarmEventService, AlarmEventService>();
builder.Services.AddScoped<IStatisticsService, StatisticsService>();
// Erases what has been in the bin (Papperskorg) longer than 30 days.
builder.Services.AddHostedService<TrashEraseService>();
builder.Services.AddScoped<ISharePointSyncService, SharePointSyncService>();
builder.Services.AddScoped<SharePointUploadService>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<SmsAlarmService>();
builder.Services.AddHttpClient<IElksApi, ElksApi>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<ElksAccount>();
builder.Services.AddScoped<IAlertSmsSender, ElksAlertSmsSender>();
// The company's own 46elks password (SMS-larm) is kept encrypted in the database.
var dataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("DefaultConnection")).DataSource;
var keysFolder = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataSource))!, "keys"));
// Kept beside the database (back them up together), readable by any account on this machine.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Larmcentralen").PersistKeysToFileSystem(keysFolder);
if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
builder.Services.AddSingleton<HandledSmsIds>();
// Fetches new alarm SMS from 46elks, so the API needs no public address.
builder.Services.AddSingleton<ElksSmsFetcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ElksSmsFetcher>());

// Configurations
builder.Services.Configure<ElksOptions>(
    builder.Configuration.GetSection("Elks"));
builder.Services.Configure<SharePointOptions>(
    builder.Configuration.GetSection("SharePoint"));

// API keys: the read key gives the User role, the admin key the Admin role.
builder.Services.AddApiKeySecurity(builder.Configuration);

var app = builder.Build();

// "--seed-demo" is for a throwaway test database only: refuse before anything (even a migration) touches the database.
var seedDemo = args.Contains("--seed-demo");
if (seedDemo && !app.Environment.IsDevelopment())
{
    Console.Error.WriteLine("--seed-demo körs bara med ASPNETCORE_ENVIRONMENT=Development, mot en testdatabas.");
    Environment.Exit(2);
}

// Create the database file if needed and bring it up to date.
using (var scope = app.Services.CreateScope())
{
    await SqliteSetup.InitialiseAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
}

// "--seed-demo": fill an EMPTY database with the invented demo plant, then exit (scripts/demo.ps1 uses it).
// Exit code 0 seeded, 3 the database already has data (left untouched), 2 refused (not Development), 1 failed.
if (seedDemo)
{
    using var seedScope = app.Services.CreateScope();
    var seeded = await seedScope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
    Console.WriteLine(seeded.Message);
    Environment.Exit(seeded.Outcome switch { DemoSeeder.Outcome.Seeded => 0, DemoSeeder.Outcome.NotEmpty => 3, _ => 1 });
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseApiKeySecurity();
app.MapControllers();

app.Run();

// Lets the API tests start the app with WebApplicationFactory.
public partial class Program { }
