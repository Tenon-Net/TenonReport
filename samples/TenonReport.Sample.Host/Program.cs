using TenonReport.Engine;
using TenonReport.Engine.Fonts;
using TenonReport.Sample.Host;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});

builder.Services.AddSingleton<ReportFontRegistry>(sp =>
    FontBootstrap.CreateRegistry(sp.GetRequiredService<ILoggerFactory>().CreateLogger("FontBootstrap")));
builder.Services.AddSingleton(sp => new ReportRenderer(sp.GetRequiredService<ReportFontRegistry>()));
builder.Services.AddSingleton(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var root = configuration["SampleHost:StorageRoot"];
    return new HostStorageService(string.IsNullOrWhiteSpace(root) ? Path.Combine(env.ContentRootPath, "App_Data") : root);
});

var app = builder.Build();

app.Services.GetRequiredService<HostStorageService>().SeedDefaultTemplate();
app.MapHostApi();

app.Run();

public partial class Program;
