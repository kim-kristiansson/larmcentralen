using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Larmcentralen.Api.Realtime;
using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services;
using Larmcentralen.Application.Services.SharePoint;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Larmcentralen.Infrastructure.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Anything that isn't a read needs the Admin role, see RequireAdminForWritesConvention.
// After a successful write the open apps are told to sync (DataChangedFilter, LarmHub).
builder.Services.AddControllers(o =>
    {
        o.Conventions.Add(new RequireAdminForWritesConvention());
        o.Filters.Add<DataChangedFilter>();
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    });

// Live taps to the open apps ("an alarm came in", "the data changed"). Built into ASP.NET Core: no Azure service.
builder.Services.AddSignalR();
builder.Services.AddSingleton<ILiveNotifier, SignalRLiveNotifier>();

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
builder.Services.AddScoped<IFeedbackRepository, FeedbackRepository>();
builder.Services.AddScoped<IPictureRepository, PictureRepository>();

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
builder.Services.AddScoped<DemoOverlay>();
builder.Services.AddScoped<IEquipmentTypeService, EquipmentTypeService>();
builder.Services.AddScoped<IAlarmEventService, AlarmEventService>();
builder.Services.AddScoped<IStatisticsService, StatisticsService>();
// Votes, synpunkter and förslag from operators (Från operatörerna).
builder.Services.AddScoped<IFeedbackService, FeedbackService>();
// Erases what has been in the bin (Papperskorg), and pictures nothing uses, longer than 30 days.
builder.Services.AddHostedService<TrashEraseService>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<SmsAlarmService>();
builder.Services.AddHttpClient<IElksApi, ElksApi>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<ElksAccount>();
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

// The optional copy of the instruktioner in SharePoint. Does nothing until it is set up under Inställningar.
builder.Services.AddSingleton<ISharePointCertificates, WindowsSharePointCertificates>();
builder.Services.AddSingleton<SharePointCredential>();
builder.Services.AddSingleton<SharePointSignIn>(sp => sp.GetRequiredService<SharePointCredential>().GetTokenAsync);
builder.Services.AddSingleton(sp => new SharePointConnection(
    sp.GetRequiredService<IServiceScopeFactory>(),
    sp.GetRequiredService<IOptions<SharePointOptions>>(),
    SharePointOptions.IsTestDatabase(
        new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(
            sp.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection")).DataSource,
        Path.GetTempPath())));
builder.Services.AddSingleton<SharePointSyncState>();
builder.Services.AddTransient<NeverDeleteHandler>();
builder.Services.AddHttpClient(nameof(GraphSharePointLibrary), c => c.Timeout = TimeSpan.FromMinutes(2))
    .AddHttpMessageHandler<NeverDeleteHandler>();
builder.Services.AddScoped(sp =>
{
    var connection = sp.GetRequiredService<SharePointConnection>().Current;
    var signIn = sp.GetRequiredService<SharePointSignIn>();
    return new GraphSharePointLibrary(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GraphSharePointLibrary)), connection, ct => signIn(connection, ct));
});
builder.Services.AddScoped<ISharePointLibrary>(sp => sp.GetRequiredService<GraphSharePointLibrary>());
builder.Services.AddScoped<ISharePointDocumentRepository, SharePointDocumentRepository>();
builder.Services.AddScoped<ISharePointSettingsRepository, SharePointSettingsRepository>();
builder.Services.AddScoped<SharePointSync>();
builder.Services.AddScoped<SharePointSetup>();
builder.Services.AddHostedService<SharePointSyncWorker>();

// Configurations
builder.Services.Configure<ElksOptions>(
    builder.Configuration.GetSection("Elks"));
builder.Services.Configure<SharePointOptions>(
    builder.Configuration.GetSection("SharePoint"));

// Operators may send votes, synpunkter and förslag with the read key: at most RateLimits:ContributePerMinute (default
// 120) a minute per address. Behind a proxy (Caddy) every app shares the proxy's address, so it is one limit for all.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(ContributeAttribute.RateLimitName, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "", _ => new FixedWindowRateLimiterOptions
        {
            // Read here, not at start-up, so settings added late (tests) count too.
            PermitLimit = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:ContributePerMinute", 120),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

// API keys: the read key gives the User role, the admin key the Admin role.
builder.Services.AddApiKeySecurity(builder.Configuration);

var app = builder.Build();

// Demo modes (scripts/demo.ps1), for a throwaway test database only. Checked before anything, even a migration,
// touches a database. "--seed-demo" fills an empty one with an invented plant. "--seed-demo-overlay [--from <db>]"
// copies a real database (read only, VACUUM INTO) into a target under the temp folder when the target doesn't
// exist yet, and adds mock data on top. Exit codes: 0 done, 3 already has data (left as it is), 2 refused, 1 failed.
var seedDemo = args.Contains("--seed-demo");
var overlayDemo = args.Contains("--seed-demo-overlay");
if (seedDemo || overlayDemo)
{
    var fromIndex = Array.IndexOf(args, "--from");
    var from = fromIndex >= 0 && fromIndex + 1 < args.Length ? Path.GetFullPath(args[fromIndex + 1]) : null;
    var target = Path.GetFullPath(dataSource);
    var realDb = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "data", "larmcentralen.db"));
    var refusal = DemoGuard.Refusal(app.Environment.EnvironmentName, target, realDb, Path.GetTempPath(), overlayDemo)
                  ?? (from is not null && string.Equals(from, target, StringComparison.OrdinalIgnoreCase)
                      ? "Kopian kan inte skrivas över originalet." : null);
    if (refusal is not null)
    {
        Console.Error.WriteLine(refusal);
        Environment.Exit(2);
    }
    // A copy whose overlay never finished (a crash, a closed window) still has the real SMS settings: never reuse it.
    var unfinished = target + ".unfinished";
    if (overlayDemo && File.Exists(unfinished))
    {
        foreach (var file in new[] { target, target + "-wal", target + "-shm", unfinished })
            if (File.Exists(file)) File.Delete(file);
        Console.WriteLine("En tidigare demokopia blev inte klar: den är borttagen och görs om.");
    }
    if (overlayDemo && from is null && !File.Exists(target))
    {
        Console.Error.WriteLine("--seed-demo-overlay behöver --from <databas att kopiera>.");
        Environment.Exit(2);
    }
    if (overlayDemo && from is not null && !File.Exists(target))
    {
        if (!File.Exists(from))
        {
            Console.Error.WriteLine($"Databasen att kopiera finns inte: {from}");
            Environment.Exit(1);
        }
        // A consistent copy even while the real API is running; the original is only opened for reading.
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(unfinished, "");
        await using var source = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = from,
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
        }.ToString());
        await source.OpenAsync();
        await using var vacuum = source.CreateCommand();
        vacuum.CommandText = "VACUUM INTO $target";
        vacuum.Parameters.AddWithValue("$target", target);
        await vacuum.ExecuteNonQueryAsync();
        Console.WriteLine($"Kopierade databasen till {target}.");
    }
    else if (overlayDemo && File.Exists(target))
    {
        Console.WriteLine("Demots kopia finns redan: den används som den är (-Reset kopierar på nytt).");
        Environment.Exit(3);
    }
}

// Create the database file if needed and bring it up to date.
using (var scope = app.Services.CreateScope())
{
    await SqliteSetup.InitialiseAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
}

if (overlayDemo)
{
    using var overlayScope = app.Services.CreateScope();
    var overlaid = await overlayScope.ServiceProvider.GetRequiredService<DemoOverlay>().ApplyAsync();
    Console.WriteLine(overlaid.Message);
    // Only a finished overlay (SMS settings cleared, mock data in) makes the copy usable; otherwise it is made again next time.
    if (overlaid.Ok) File.Delete(Path.GetFullPath(dataSource) + ".unfinished");
    Environment.Exit(overlaid.Ok ? 0 : 1);
}

// "--seed-demo": fill an EMPTY database with the invented demo plant, then exit.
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
app.UseRateLimiter();
app.MapControllers();
// Same API keys as the controllers (fallback policy: read key or admin key).
app.MapHub<LarmHub>(LarmHub.Path);

app.Run();

// Lets the API tests start the app with WebApplicationFactory.
public partial class Program { }
