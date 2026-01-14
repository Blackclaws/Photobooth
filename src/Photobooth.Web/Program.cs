using MudBlazor.Services;
using Photobooth.Web.Components;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.PhotoCapture.Services;
using Photobooth.Web.Features.Printing;
using Photobooth.Web.Features.QrCode;
using Photobooth.Web.Infrastructure.Camera;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.LiveView;
using Photobooth.Web.Infrastructure.Platform;
using Photobooth.Web.Infrastructure.Storage;
using Photobooth.Web.Features.Gallery;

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

// MudBlazor
builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomCenter;
    config.SnackbarConfiguration.PreventDuplicates = false;
    config.SnackbarConfiguration.VisibleStateDuration = 3000;
});

// Blazor
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// SignalR for live view
builder.Services.AddSignalR();

// Infrastructure services
builder.Services.AddSingleton<IPlatformService, PlatformService>();
builder.Services.AddSingleton<IImageRepository, JsonFileImageRepository>();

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

// Feature services
builder.Services.AddScoped<IImageService, ImageService>();
builder.Services.AddScoped<IGalleryService, GalleryService>();
builder.Services.AddScoped<IPrintService, PrintService>();
builder.Services.AddScoped<IQrCodeService, QrCodeService>();
builder.Services.AddScoped<PhotoboothOrchestrator>();

var app = builder.Build();

// Ensure directories exist
var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PhotoboothOptions>>().Value;
Directory.CreateDirectory(options.ImagesDirectory);
Directory.CreateDirectory(options.ThumbsDirectory);
Directory.CreateDirectory(options.RawsDirectory);
Directory.CreateDirectory(options.DataDirectory);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

// Serve runtime-generated files (images, thumbs) from wwwroot
app.UseStaticFiles();

// Serve build-time static assets
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// SignalR hub for live view
app.MapHub<LiveViewHub>("/liveviewhub");

// Image serving endpoints
app.MapImageEndpoints();

app.Run();
