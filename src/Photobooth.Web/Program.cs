using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
using Photobooth.Web.Features.Gallery;
using Photobooth.Web.Features.PhotoCapture.Services;
using Photobooth.Web.Features.Printing;
using Photobooth.Web.Features.QrCode;
using Photobooth.Web.Infrastructure.Camera;
using Photobooth.Web.Infrastructure.Capture;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Input;
using Photobooth.Web.Infrastructure.LiveView;
using Photobooth.Web.Infrastructure.Matting;
using Photobooth.Web.Infrastructure.Platform;
using Photobooth.Web.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);

// Configuration
builder.Services.Configure<PhotoboothOptions>(
    builder.Configuration.GetSection(PhotoboothOptions.SectionName));
builder.Services.Configure<CameraOptions>(
    builder.Configuration.GetSection(CameraOptions.SectionName));
builder.Services.Configure<PrintOptions>(
    builder.Configuration.GetSection(PrintOptions.SectionName));
builder.Services.Configure<CloudShareOptions>(
    builder.Configuration.GetSection(CloudShareOptions.SectionName));
builder.Services.Configure<FootpedalOptions>(
    builder.Configuration.GetSection(FootpedalOptions.SectionName));
builder.Services.Configure<MattingOptions>(
    builder.Configuration.GetSection(MattingOptions.SectionName));

// Controllers for API
builder.Services.AddControllers();

// SignalR for live view
builder.Services.AddSignalR();

// CORS for WASM client (development)
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

// Infrastructure services
builder.Services.AddSingleton<IPlatformService, PlatformService>();
builder.Services.AddSingleton<IImageRepository, FileSystemImageRepository>();

// Camera service - select based on development mode
builder.Services.AddSingleton<ICameraService>(sp =>
{
    var photoboothOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PhotoboothOptions>>();
    var cameraOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CameraOptions>>();
    var platform = sp.GetRequiredService<IPlatformService>();
    var logger = sp.GetRequiredService<ILogger<GPhoto2CameraService>>();

    if (photoboothOptions.Value.DevelopmentMode)
    {
        return new DevelopmentCameraService(
            sp.GetRequiredService<ILogger<DevelopmentCameraService>>());
    }

    return new GPhoto2CameraService(cameraOptions, platform, logger);
});

// Live view hosted service - runs continuously, auto-reconnects
builder.Services.AddSingleton<MjpegLiveViewService>();
builder.Services.AddSingleton<ILiveViewService>(sp => sp.GetRequiredService<MjpegLiveViewService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<MjpegLiveViewService>());

// Print queue monitoring - tracks CUPS queue state
builder.Services.AddSingleton<IPrintQueueService, PrintQueueService>();
builder.Services.AddHostedService<PrintQueueMonitorService>();

// Footpedal input service (Linux only)
if (OperatingSystem.IsLinux())
{
    builder.Services.AddSingleton<IFootpedalService, LinuxInputService>();
    builder.Services.AddHostedService(sp => (LinuxInputService)sp.GetRequiredService<IFootpedalService>());
    builder.Services.AddHostedService<FootpedalCaptureService>();
}

// Feature services (scoped for API requests)
builder.Services.AddScoped<IImageService, ImageService>();
builder.Services.AddScoped<IGalleryService, GalleryService>();
builder.Services.AddScoped<IPrintService, PrintService>();
builder.Services.AddScoped<IQrCodeService, QrCodeService>();

// Greenscreen / background replacement.
// Provision the configured model at startup; if it cannot be made available, the
// feature disables itself gracefully (the Background button is hidden client-side).
var mattingOptions = builder.Configuration.GetSection(MattingOptions.SectionName).Get<MattingOptions>()
    ?? new MattingOptions();
string? resolvedModelPath = null;
if (mattingOptions.Enabled)
{
    using var provisionHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
    using var provisionLoggerFactory = LoggerFactory.Create(b => b.AddConsole());
    var provLogger = provisionLoggerFactory.CreateLogger<ModelProvisioner>();
    resolvedModelPath = new ModelProvisioner(provisionHttp, provLogger)
        .EnsureModelAsync(mattingOptions.Active, mattingOptions.ModelsDirectory)
        .GetAwaiter().GetResult();
}
var backgroundsEnabled = mattingOptions.Enabled && resolvedModelPath is not null;

builder.Services.AddSingleton(new BackgroundsAvailability(backgroundsEnabled));
builder.Services.AddSingleton<IBackgroundSelectionStore, BackgroundSelectionStore>();

if (backgroundsEnabled)
{
    builder.Services.AddSingleton<IMatteQueue, MatteQueue>();
    builder.Services.AddSingleton<IMatteModel>(_ => new OnnxMatteModel(mattingOptions.Active));
    builder.Services.AddSingleton<IOnnxSession>(_ => new OnnxSession(resolvedModelPath!));
    builder.Services.AddSingleton<IMatteService, MatteService>();
    builder.Services.AddHostedService<MatteQueueWorker>();
    builder.Services.AddSingleton<IBackgroundCatalog, BackgroundCatalog>();
    builder.Services.AddScoped<ICompositingService, CompositingService>();
}
else
{
    // No worker to drain a real queue when the feature is off.
    builder.Services.AddSingleton<IMatteQueue, NullMatteQueue>();
}

var app = builder.Build();

// Ensure directories exist
var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PhotoboothOptions>>().Value;
Directory.CreateDirectory(options.ImagesDirectory);
Directory.CreateDirectory(options.ThumbsDirectory);
Directory.CreateDirectory(options.DisplaysDirectory);
Directory.CreateDirectory(options.RawsDirectory);
Directory.CreateDirectory(options.DeletedDirectory);
Directory.CreateDirectory(options.DataDirectory);
Directory.CreateDirectory(options.BackgroundsDirectory);
Directory.CreateDirectory(options.MattesDirectory);

// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseCors();

// Serve Blazor WASM files and static assets
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.UseRouting();

// Map API controllers
app.MapControllers();

// SignalR hub for live view
app.MapHub<LiveViewHub>("/liveviewhub");

// SignalR hub for print queue updates
app.MapHub<PrintQueueHub>("/printqueuehub");

// SignalR hub for capture triggers (footpedal)
app.MapHub<CaptureHub>("/capturehub");

// Image serving endpoints
app.MapImageEndpoints();

// Background-replacement endpoints (only when the feature is available)
if (backgroundsEnabled)
    app.MapBackgroundEndpoints();

// Fallback to index.html for SPA routing
app.MapFallbackToFile("index.html");

app.Run();
