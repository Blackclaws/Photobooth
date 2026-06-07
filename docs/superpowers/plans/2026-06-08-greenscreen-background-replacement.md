# Greenscreen / Background Replacement Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let photobooth guests replace the real-world background behind themselves with a chosen backdrop, after capture, using local CPU-only ONNX person-matting — without modifying the original capture.

**Architecture:** A background worker computes a cached alpha matte (cut-out) for each captured photo using an ONNX model (BiRefNet-lite high tier / MODNet light tier) run on a downscaled copy and refined with a guided filter. When a guest picks a backdrop, the server composites `original·α + backdrop·(1−α)` into a *sibling* JPEG (`{base}__bg.jpg`) that lives in the Nextcloud-synced images directory, so existing print + QR sharing work unchanged. The filesystem stays the source of truth; a sibling-file naming convention encodes the "active variant".

**Tech Stack:** .NET 10, ASP.NET Core (ApiController + minimal-API endpoints), Blazor WASM + MudBlazor, SixLabors.ImageSharp 3.1.12, Microsoft.ML.OnnxRuntime (CPU), xUnit.

**Spec:** `docs/superpowers/specs/2026-06-08-greenscreen-background-replacement-design.md`

---

## File Structure & Interfaces (locked before tasks)

### New files — server (`src/Photobooth.Web`)
| File | Responsibility |
|------|----------------|
| `Configuration/MattingOptions.cs` | `MattingOptions`, `MattingTier` enum, `MatteModelDescriptor`, `NormalizationKind`, `ChannelOrder` |
| `Infrastructure/Matting/GuidedFilter.cs` | Edge-preserving refinement of the alpha matte (pure, no deps beyond arrays) |
| `Infrastructure/Matting/IMatteModel.cs` | Model abstraction: input size, tensor fill, output activation |
| `Infrastructure/Matting/OnnxMatteModel.cs` | Single impl parameterized by `MatteModelDescriptor` |
| `Infrastructure/Matting/IOnnxSession.cs` | Thin wrapper over `InferenceSession.Run` (so the service is testable without a model file) |
| `Infrastructure/Matting/OnnxSession.cs` | Real `IOnnxSession` over `Microsoft.ML.OnnxRuntime` |
| `Infrastructure/Matting/IMatteService.cs` | Orchestrates matte computation + cache; status query |
| `Infrastructure/Matting/MatteService.cs` | Implementation of the above |
| `Infrastructure/Matting/IMatteQueue.cs` | Enqueue + per-file job state |
| `Infrastructure/Matting/MatteQueue.cs` | Channel-backed queue + `MatteJobState` |
| `Infrastructure/Matting/MatteQueueWorker.cs` | `BackgroundService` consumer (concurrency 1) |
| `Infrastructure/Matting/ModelProvisioner.cs` | Ensure model file present (download + SHA-256) or disable gracefully |
| `Infrastructure/Images/ImageVariants.cs` | Sibling-composite naming + effective-file resolver |
| `Features/Backgrounds/IBackgroundCatalog.cs` | List/serve operator backdrops |
| `Features/Backgrounds/BackgroundCatalog.cs` | Filesystem-backed catalog + thumbnails |
| `Features/Backgrounds/IBackgroundSelectionStore.cs` | Persist which backdrop is applied per photo |
| `Features/Backgrounds/BackgroundSelectionStore.cs` | JSON sidecar impl |
| `Features/Backgrounds/ICompositingService.cs` | Apply/remove composite |
| `Features/Backgrounds/CompositingService.cs` | Implementation |
| `Features/Backgrounds/BackgroundEndpoints.cs` | Minimal-API endpoints for backgrounds + apply/remove/status |

### Modified files — server
| File | Change |
|------|--------|
| `Photobooth.Web.csproj` | Add `Microsoft.ML.OnnxRuntime` package |
| `Configuration/PhotoboothOptions.cs` | Add `EnableBackgrounds`, `BackgroundsDirectory`, `MattesDirectory`, `CompositesEnabled` flag wiring |
| `Program.cs` | Register services + hosted worker; create new dirs; run provisioner; map background endpoints |
| `appsettings.json` | Add `Photobooth:Matting` + background dirs |
| `Infrastructure/Images/IImageService.cs` / `ImageService.cs` | Enqueue matte after `ProcessCapturedImageAsync`; delete matte/composite/sidecar in `DeleteImageAsync` |
| `Infrastructure/Storage/FileSystemImageRepository.cs` | Exclude `*__bg.jpg` variants from listing |
| `Api/PhotoboothController.cs` | Gallery returns effective URLs + flags; QR resolves effective file; expose `EnableBackgrounds` in config |
| `Features/Printing/PrintService.cs` | Resolve effective file (print composite when applied) |

### New / modified files — shared & client
| File | Change |
|------|--------|
| `src/Photobooth.Shared/ImageInfo.cs` | Add `HasBackground`, `AppliedBackgroundId` |
| `src/Photobooth.Shared/ApiModels.cs` | Add `EnableBackgrounds` to `ClientConfig`; add `BackgroundInfo`, `ApplyBackgroundRequest`, `MatteStatusResponse` |
| `src/Photobooth.Client/Services/PhotoboothApiClient.cs` | Add background methods |
| `src/Photobooth.Client/Components/BackgroundPicker.razor` | New picker component |
| `src/Photobooth.Client/Components/ResultScreen.razor` | Add Background button + picker |
| `src/Photobooth.Client/Components/ImageLightbox.razor` | Add Background button + picker |
| `src/Photobooth.Client/wwwroot/locales/{de,en}.json` | New strings |

### New test project
| File | Responsibility |
|------|----------------|
| `src/Photobooth.Tests/Photobooth.Tests.csproj` | xUnit test project |
| `src/Photobooth.Tests/*` | Unit tests per task |

### Locked interface signatures (referenced by multiple tasks)

```csharp
// Configuration/MattingOptions.cs
namespace Photobooth.Web.Configuration;

public enum MattingTier { Light, High }
public enum NormalizationKind { ImageNet, Symmetric127 }   // (v/255-mean)/std  |  (v-127.5)/127.5
public enum ChannelOrder { Rgb, Bgr }

public sealed record MatteModelDescriptor
{
    public required string ModelFileName { get; init; }
    public required string DownloadUrl { get; init; }
    public required string Sha256 { get; init; }            // pinned at provisioning time
    public required int InputSize { get; init; }
    public required NormalizationKind Normalization { get; init; }
    public required ChannelOrder ChannelOrder { get; init; }
    public bool OutputIsLogits { get; init; }               // apply sigmoid if true
}

public sealed class MattingOptions
{
    public const string SectionName = "Photobooth:Matting";
    public bool Enabled { get; set; } = true;
    public MattingTier Tier { get; set; } = MattingTier.High;
    public string ModelsDirectory { get; set; } = "./data/models";
    public int? InferenceResolutionOverride { get; set; }   // null => descriptor default
    public bool RefineWithGuidedFilter { get; set; } = true;
    public int GuidedFilterRadius { get; set; } = 8;
    public double GuidedFilterEpsilon { get; set; } = 1e-4;
    public int MaxConcurrentMatteJobs { get; set; } = 1;    // reserved; worker is single-threaded in v1

    public MatteModelDescriptor High { get; set; } = new()
    {
        ModelFileName = "birefnet_lite.onnx",
        DownloadUrl = "https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx",
        Sha256 = "",                                        // filled in Task 11 (verified download)
        InputSize = 1024,
        Normalization = NormalizationKind.ImageNet,
        ChannelOrder = ChannelOrder.Rgb,
        OutputIsLogits = false,
    };

    public MatteModelDescriptor Light { get; set; } = new()
    {
        ModelFileName = "modnet_portrait.onnx",
        DownloadUrl = "https://huggingface.co/DavG25/modnet-pretrained-models/resolve/main/models/modnet_photographic_portrait_matting.onnx",
        Sha256 = "",                                        // filled in Task 11 (verified download)
        InputSize = 512,
        Normalization = NormalizationKind.Symmetric127,
        ChannelOrder = ChannelOrder.Bgr,                    // community ONNX export expects BGR
        OutputIsLogits = false,
    };

    public MatteModelDescriptor Active => Tier == MattingTier.High ? High : Light;
    public int InferenceSize => InferenceResolutionOverride ?? Active.InputSize;
}
```

```csharp
// Infrastructure/Matting/IMatteModel.cs
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Web.Infrastructure.Matting;

public interface IMatteModel
{
    int InputSize { get; }
    bool OutputIsLogits { get; }
    /// <summary>Fill an NCHW float buffer (length 3*InputSize*InputSize) from an already-resized image.</summary>
    void WriteInputTensor(Image<Rgb24> resized, Span<float> destNchw);
}
```

```csharp
// Infrastructure/Matting/IOnnxSession.cs
namespace Photobooth.Web.Infrastructure.Matting;
public interface IOnnxSession
{
    /// <summary>Run 1x3xSxS input, return SxS single-channel output (row-major).</summary>
    float[] Run(ReadOnlySpan<float> chwInput, int size);
}
```

```csharp
// Infrastructure/Matting/IMatteService.cs
namespace Photobooth.Web.Infrastructure.Matting;
public enum MatteStatus { None, Processing, Ready, Failed }
public interface IMatteService
{
    /// <summary>Compute (if absent) and cache the alpha matte PNG for a base capture file. Returns the matte path.</summary>
    Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default);
    MatteStatus GetStatus(string baseFileName);
}
```

```csharp
// Infrastructure/Matting/IMatteQueue.cs
namespace Photobooth.Web.Infrastructure.Matting;
public enum MatteJobState { Unknown, Pending, Processing, Done, Failed }
public interface IMatteQueue
{
    void Enqueue(string baseFileName);
    MatteJobState GetState(string baseFileName);
    IAsyncEnumerable<string> DequeueAllAsync(CancellationToken ct);
    void SetState(string baseFileName, MatteJobState state);
}
```

```csharp
// Features/Backgrounds/ICompositingService.cs
using Photobooth.Web.Infrastructure.Images;
namespace Photobooth.Web.Features.Backgrounds;
public interface ICompositingService
{
    Task ApplyAsync(string baseFileName, string backgroundId, CancellationToken ct = default);
    Task RemoveAsync(string baseFileName, CancellationToken ct = default);
}
```

```csharp
// Features/Backgrounds/IBackgroundCatalog.cs
using Photobooth.Shared;
namespace Photobooth.Web.Features.Backgrounds;
public interface IBackgroundCatalog
{
    IReadOnlyList<BackgroundInfo> List();
    string? ResolveFullPath(string id);   // null if not found / invalid
}
```

```csharp
// Features/Backgrounds/IBackgroundSelectionStore.cs
namespace Photobooth.Web.Features.Backgrounds;
public interface IBackgroundSelectionStore
{
    void Save(string baseFileName, string backgroundId);
    string? Read(string baseFileName);
    void Delete(string baseFileName);
}
```

```csharp
// src/Photobooth.Shared/ApiModels.cs additions
public sealed record BackgroundInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ThumbnailUrl { get; init; }
}
public sealed record ApplyBackgroundRequest { public required string BackgroundId { get; init; } }
public sealed record MatteStatusResponse { public required string Status { get; init; } } // none|processing|ready|failed
```

---

## Task 1: Test project + ONNX dependency

**Files:**
- Create: `src/Photobooth.Tests/Photobooth.Tests.csproj`
- Create: `src/Photobooth.Tests/SmokeTests.cs`
- Modify: `Photobooth.slnx`
- Modify: `src/Photobooth.Web/Photobooth.Web.csproj`

- [ ] **Step 1: Create the test project file**

`src/Photobooth.Tests/Photobooth.Tests.csproj`:
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../Photobooth.Web/Photobooth.Web.csproj" />
    <ProjectReference Include="../Photobooth.Shared/Photobooth.Shared.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Write a smoke test**

`src/Photobooth.Tests/SmokeTests.cs`:
```csharp
namespace Photobooth.Tests;

public class SmokeTests
{
    [Fact]
    public void TestProject_Runs()
    {
        Assert.Equal(4, 2 + 2);
    }
}
```

- [ ] **Step 3: Add ONNX Runtime to the web project**

Add inside the existing `<ItemGroup>` of `src/Photobooth.Web/Photobooth.Web.csproj` (next to `SixLabors.ImageSharp`):
```xml
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.1" />
```
Do **not** add `Microsoft.ML.OnnxRuntime.Gpu`.

- [ ] **Step 4: Register the test project in the solution**

Run: `dotnet sln Photobooth.slnx add src/Photobooth.Tests/Photobooth.Tests.csproj`
Expected: "Project ... added to the solution."

- [ ] **Step 5: Build + run the smoke test**

Run: `dotnet test src/Photobooth.Tests/Photobooth.Tests.csproj`
Expected: PASS (1 test). This also proves `Microsoft.ML.OnnxRuntime` restores on this machine.

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Tests/ Photobooth.slnx src/Photobooth.Web/Photobooth.Web.csproj
git commit -m "chore(test): add Photobooth.Tests xUnit project and OnnxRuntime dependency"
```

---

## Task 2: Configuration options

**Files:**
- Create: `src/Photobooth.Web/Configuration/MattingOptions.cs`
- Modify: `src/Photobooth.Web/Configuration/PhotoboothOptions.cs`
- Modify: `src/Photobooth.Web/appsettings.json`
- Test: `src/Photobooth.Tests/Configuration/MattingOptionsTests.cs`

- [ ] **Step 1: Write the failing test**

`src/Photobooth.Tests/Configuration/MattingOptionsTests.cs`:
```csharp
using Photobooth.Web.Configuration;
namespace Photobooth.Tests.Configuration;

public class MattingOptionsTests
{
    [Fact]
    public void Active_Tier_High_Returns_High_Descriptor()
    {
        var o = new MattingOptions { Tier = MattingTier.High };
        Assert.Equal(o.High, o.Active);
        Assert.Equal(1024, o.InferenceSize);
    }

    [Fact]
    public void Active_Tier_Light_Returns_Light_Descriptor()
    {
        var o = new MattingOptions { Tier = MattingTier.Light };
        Assert.Equal(o.Light, o.Active);
        Assert.Equal(512, o.InferenceSize);
        Assert.Equal(ChannelOrder.Bgr, o.Active.ChannelOrder);
    }

    [Fact]
    public void InferenceResolutionOverride_Wins()
    {
        var o = new MattingOptions { Tier = MattingTier.High, InferenceResolutionOverride = 768 };
        Assert.Equal(768, o.InferenceSize);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MattingOptionsTests"`
Expected: FAIL — `MattingOptions` does not exist (compile error).

- [ ] **Step 3: Create `MattingOptions.cs`**

Create `src/Photobooth.Web/Configuration/MattingOptions.cs` with the full contents from the "Locked interface signatures" section above (the `MattingOptions` block).

- [ ] **Step 4: Add the `PhotoboothOptions` fields**

In `src/Photobooth.Web/Configuration/PhotoboothOptions.cs`, after the `Language` property (line ~103), add:
```csharp
    /// <summary>Enable the background-replacement (greenscreen) feature.</summary>
    public bool EnableBackgrounds { get; set; } = true;

    /// <summary>Directory holding operator-provided backdrop images.</summary>
    public string BackgroundsDirectory { get; set; } = "./data/backgrounds";

    /// <summary>Directory for the internal alpha-matte cache (regenerable).</summary>
    public string MattesDirectory { get; set; } = "./data/matte";
```

- [ ] **Step 5: Add config to appsettings.json**

In `src/Photobooth.Web/appsettings.json`, inside the `"Photobooth"` object (after `"Language": "de"`), add:
```json
    ,"EnableBackgrounds": true,
    "BackgroundsDirectory": "./data/backgrounds",
    "MattesDirectory": "./data/matte",
    "Matting": {
      "Enabled": true,
      "Tier": "High",
      "ModelsDirectory": "./data/models",
      "RefineWithGuidedFilter": true
    }
```

- [ ] **Step 6: Run the test**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MattingOptionsTests"`
Expected: PASS (3 tests).

- [ ] **Step 7: Commit**

```bash
git add src/Photobooth.Web/Configuration/ src/Photobooth.Web/appsettings.json src/Photobooth.Tests/Configuration/
git commit -m "feat(matting): add MattingOptions and background config"
```

---

## Task 3: Guided filter

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/GuidedFilter.cs`
- Test: `src/Photobooth.Tests/Matting/GuidedFilterTests.cs`

The guided filter refines a float alpha matte `p` using a grayscale guide `I` (the original luminance), recovering edges lost to downscaling. Both are row-major `float[]` of length `w*h`, values in `[0,1]`.

- [ ] **Step 1: Write the failing tests**

`src/Photobooth.Tests/Matting/GuidedFilterTests.cs`:
```csharp
using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class GuidedFilterTests
{
    [Fact]
    public void Constant_Input_Returns_Constant()
    {
        int w = 8, h = 8;
        var guide = new float[w * h];   // all zeros
        var p = new float[w * h];
        Array.Fill(p, 0.5f);

        var outp = GuidedFilter.Apply(guide, p, w, h, radius: 2, eps: 1e-4);

        foreach (var v in outp)
            Assert.Equal(0.5f, v, 3);   // 3 decimal places tolerance
    }

    [Fact]
    public void Output_Stays_In_Unit_Range()
    {
        int w = 16, h = 16;
        var guide = new float[w * h];
        var p = new float[w * h];
        for (int i = 0; i < p.Length; i++) { guide[i] = (i % 16) / 15f; p[i] = i < p.Length / 2 ? 0f : 1f; }

        var outp = GuidedFilter.Apply(guide, p, w, h, radius: 3, eps: 1e-3);

        Assert.All(outp, v => Assert.InRange(v, -0.01f, 1.01f));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~GuidedFilterTests"`
Expected: FAIL — `GuidedFilter` not defined.

- [ ] **Step 3: Implement the guided filter**

`src/Photobooth.Web/Infrastructure/Matting/GuidedFilter.cs`:
```csharp
namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// He et al. guided filter for single-channel guide + single-channel input.
/// Used to recover hair/edge detail in an upscaled alpha matte using the
/// full-resolution luminance as guide. All arrays are row-major, length w*h.
/// </summary>
public static class GuidedFilter
{
    public static float[] Apply(float[] guide, float[] p, int w, int h, int radius, double eps)
    {
        var meanI  = BoxFilter(guide, w, h, radius);
        var meanP  = BoxFilter(p, w, h, radius);
        var corrI  = BoxFilter(Mul(guide, guide, w * h), w, h, radius);
        var corrIp = BoxFilter(Mul(guide, p, w * h), w, h, radius);

        int n = w * h;
        var a = new float[n];
        var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            double varI = corrI[i] - (double)meanI[i] * meanI[i];
            double covIp = corrIp[i] - (double)meanI[i] * meanP[i];
            double ai = covIp / (varI + eps);
            a[i] = (float)ai;
            b[i] = (float)(meanP[i] - ai * meanI[i]);
        }

        var meanA = BoxFilter(a, w, h, radius);
        var meanB = BoxFilter(b, w, h, radius);

        var outp = new float[n];
        for (int i = 0; i < n; i++)
            outp[i] = meanA[i] * guide[i] + meanB[i];
        return outp;
    }

    private static float[] Mul(float[] x, float[] y, int n)
    {
        var r = new float[n];
        for (int i = 0; i < n; i++) r[i] = x[i] * y[i];
        return r;
    }

    /// <summary>Mean over a (2*radius+1)^2 window using an integral image (edge-clamped).</summary>
    private static float[] BoxFilter(float[] src, int w, int h, int radius)
    {
        // Integral image with +1 padding row/col.
        var integ = new double[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            double rowSum = 0;
            for (int x = 0; x < w; x++)
            {
                rowSum += src[y * w + x];
                integ[(y + 1) * (w + 1) + (x + 1)] = integ[y * (w + 1) + (x + 1)] + rowSum;
            }
        }

        var outp = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                double s = integ[(y1 + 1) * (w + 1) + (x1 + 1)]
                         - integ[(y0) * (w + 1) + (x1 + 1)]
                         - integ[(y1 + 1) * (w + 1) + (x0)]
                         + integ[(y0) * (w + 1) + (x0)];
                int count = (y1 - y0 + 1) * (x1 - x0 + 1);
                outp[y * w + x] = (float)(s / count);
            }
        }
        return outp;
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~GuidedFilterTests"`
Expected: PASS (2 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/GuidedFilter.cs src/Photobooth.Tests/Matting/GuidedFilterTests.cs
git commit -m "feat(matting): add guided-filter matte refinement"
```

---

## Task 4: Matte model (tensor pre-processing)

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/IMatteModel.cs`
- Create: `src/Photobooth.Web/Infrastructure/Matting/OnnxMatteModel.cs`
- Test: `src/Photobooth.Tests/Matting/OnnxMatteModelTests.cs`

- [ ] **Step 1: Write the failing test**

`src/Photobooth.Tests/Matting/OnnxMatteModelTests.cs`:
```csharp
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Matting;

public class OnnxMatteModelTests
{
    private static Image<Rgb24> TwoByTwo()
    {
        // pixels: (255,0,0) (0,255,0) / (0,0,255) (255,255,255)
        var img = new Image<Rgb24>(2, 2);
        img[0, 0] = new Rgb24(255, 0, 0);
        img[1, 0] = new Rgb24(0, 255, 0);
        img[0, 1] = new Rgb24(0, 0, 255);
        img[1, 1] = new Rgb24(255, 255, 255);
        return img;
    }

    [Fact]
    public void Rgb_ImageNet_Normalization_And_Layout()
    {
        var d = new MatteModelDescriptor
        {
            ModelFileName = "x", DownloadUrl = "x", Sha256 = "", InputSize = 2,
            Normalization = NormalizationKind.ImageNet, ChannelOrder = ChannelOrder.Rgb,
        };
        var model = new OnnxMatteModel(d);
        var buf = new float[3 * 2 * 2];
        using var img = TwoByTwo();
        model.WriteInputTensor(img, buf);

        // NCHW: plane R at [0..3], pixel (0,0) red R=255 => (1-0.485)/0.229
        Assert.Equal((1f - 0.485f) / 0.229f, buf[0], 3);
        // plane G at offset 4, pixel (0,0) red G=0 => (0-0.456)/0.224
        Assert.Equal((0f - 0.456f) / 0.224f, buf[4], 3);
        // plane B at offset 8, pixel (1,1) white B=255 => (1-0.406)/0.225 at index 8+3
        Assert.Equal((1f - 0.406f) / 0.225f, buf[8 + 3], 3);
    }

    [Fact]
    public void Bgr_Symmetric_Normalization_Swaps_Channels()
    {
        var d = new MatteModelDescriptor
        {
            ModelFileName = "x", DownloadUrl = "x", Sha256 = "", InputSize = 2,
            Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr,
        };
        var model = new OnnxMatteModel(d);
        var buf = new float[3 * 2 * 2];
        using var img = TwoByTwo();
        model.WriteInputTensor(img, buf);

        // BGR: plane0 = Blue. pixel (0,0) red => B=0 => (0-127.5)/127.5 = -1
        Assert.Equal(-1f, buf[0], 3);
        // plane2 = Red. pixel (0,0) red => R=255 => (255-127.5)/127.5 = 1
        Assert.Equal(1f, buf[8], 3);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~OnnxMatteModelTests"`
Expected: FAIL — `OnnxMatteModel` not defined.

- [ ] **Step 3: Create the interface**

Create `src/Photobooth.Web/Infrastructure/Matting/IMatteModel.cs` with the `IMatteModel` block from "Locked interface signatures".

- [ ] **Step 4: Implement `OnnxMatteModel`**

`src/Photobooth.Web/Infrastructure/Matting/OnnxMatteModel.cs`:
```csharp
using Photobooth.Web.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// Single matte model implementation parameterized by a descriptor.
/// Tiers differ only by data (input size, normalization, channel order), so
/// one class covers both BiRefNet-lite (High) and MODNet (Light).
/// </summary>
public sealed class OnnxMatteModel : IMatteModel
{
    private static readonly float[] ImageNetMean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] ImageNetStd  = { 0.229f, 0.224f, 0.225f };

    private readonly MatteModelDescriptor _d;
    public OnnxMatteModel(MatteModelDescriptor descriptor) => _d = descriptor;

    public int InputSize => _d.InputSize;
    public bool OutputIsLogits => _d.OutputIsLogits;

    public void WriteInputTensor(Image<Rgb24> resized, Span<float> destNchw)
    {
        int s = _d.InputSize;
        if (resized.Width != s || resized.Height != s)
            throw new ArgumentException($"Image must be {s}x{s}, was {resized.Width}x{resized.Height}.");
        if (destNchw.Length != 3 * s * s)
            throw new ArgumentException($"destNchw must be length {3 * s * s}.");

        int plane = s * s;
        // Channel index in the output planes for source R/G/B.
        // RGB: R->0,G->1,B->2 ; BGR: B->0,G->1,R->2
        int rPlane = _d.ChannelOrder == ChannelOrder.Rgb ? 0 : 2;
        int gPlane = 1;
        int bPlane = _d.ChannelOrder == ChannelOrder.Rgb ? 2 : 0;

        var dest = destNchw; // capture for lambda-free loop
        resized.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < s; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < s; x++)
                {
                    var px = row[x];
                    int idx = y * s + x;
                    dest[rPlane * plane + idx] = Norm(px.R, 0);
                    dest[gPlane * plane + idx] = Norm(px.G, 1);
                    dest[bPlane * plane + idx] = Norm(px.B, 2);
                }
            }
        });
    }

    private float Norm(byte value, int channel) => _d.Normalization switch
    {
        NormalizationKind.ImageNet => (value / 255f - ImageNetMean[channel]) / ImageNetStd[channel],
        NormalizationKind.Symmetric127 => (value - 127.5f) / 127.5f,
        _ => value / 255f,
    };
}
```

Note for `Norm`: the `channel` argument indexes ImageNet mean/std **by destination plane meaning**. Because the ImageNet stats are near-symmetric and we pass the channel that matches the source colour (R uses index 0, G index 1, B index 2) regardless of plane order, call `Norm` with the colour's own index. Verify against the test: red pixel R uses `ImageNetMean[0]` — matches `Norm(px.R, 0)`. ✔

- [ ] **Step 5: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~OnnxMatteModelTests"`
Expected: PASS (2 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/IMatteModel.cs src/Photobooth.Web/Infrastructure/Matting/OnnxMatteModel.cs src/Photobooth.Tests/Matting/OnnxMatteModelTests.cs
git commit -m "feat(matting): add descriptor-driven ONNX matte model preprocessing"
```

---

## Task 5: ONNX session wrapper

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/IOnnxSession.cs`
- Create: `src/Photobooth.Web/Infrastructure/Matting/OnnxSession.cs`
- Test: `src/Photobooth.Tests/Matting/OnnxSessionTests.cs` (skippable integration test)

`OnnxSession` wraps `InferenceSession`. It cannot be unit-tested without a real model file, so its real test is a `[Fact(Skip=...)]`-style integration test gated on the model file existing. The *service* (Task 6) is tested with a fake `IOnnxSession`.

- [ ] **Step 1: Create the interface**

Create `src/Photobooth.Web/Infrastructure/Matting/IOnnxSession.cs` with the `IOnnxSession` block from "Locked interface signatures".

- [ ] **Step 2: Implement `OnnxSession`**

`src/Photobooth.Web/Infrastructure/Matting/OnnxSession.cs`:
```csharp
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>Real ONNX Runtime session. Thread-safe for Run(); construct once (singleton).</summary>
public sealed class OnnxSession : IOnnxSession, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _outputName;

    public OnnxSession(string modelPath)
    {
        var so = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        _session = new InferenceSession(modelPath, so);
        _inputName = _session.InputMetadata.Keys.First();
        _outputName = _session.OutputMetadata.Keys.First();
    }

    public float[] Run(ReadOnlySpan<float> chwInput, int size)
    {
        var input = new DenseTensor<float>(chwInput.ToArray(), new[] { 1, 3, size, size });
        using var results = _session.Run(
            new[] { NamedOnnxValue.CreateFromTensor(_inputName, input) },
            new[] { _outputName });
        var outTensor = results.First().AsTensor<float>();
        // Output may be (1,1,S,S) or (1,S,S); flatten the last S*S values.
        var flat = outTensor.ToArray();
        if (flat.Length == size * size) return flat;
        var tail = new float[size * size];
        Array.Copy(flat, flat.Length - size * size, tail, 0, size * size);
        return tail;
    }

    public void Dispose() => _session.Dispose();
}
```

- [ ] **Step 3: Write a skippable integration test**

`src/Photobooth.Tests/Matting/OnnxSessionTests.cs`:
```csharp
using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class OnnxSessionTests
{
    // Set PHOTOBOOTH_TEST_MODEL to an absolute .onnx path to run this locally.
    private static string? ModelPath => Environment.GetEnvironmentVariable("PHOTOBOOTH_TEST_MODEL");

    [SkippableFact]
    public void Run_Produces_Matte_Sized_Output()
    {
        Skip.If(string.IsNullOrEmpty(ModelPath) || !File.Exists(ModelPath),
            "Set PHOTOBOOTH_TEST_MODEL to a staged .onnx to run.");

        int size = 512;
        using var session = new OnnxSession(ModelPath!);
        var input = new float[3 * size * size]; // zeros
        var outp = session.Run(input, size);
        Assert.Equal(size * size, outp.Length);
    }
}
```

Add the `Xunit.SkippableFact` package to the test project (`src/Photobooth.Tests/Photobooth.Tests.csproj`, in the package `ItemGroup`):
```xml
    <PackageReference Include="Xunit.SkippableFact" Version="1.4.13" />
```

- [ ] **Step 4: Build (skipped test passes as skipped)**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~OnnxSessionTests"`
Expected: PASS with 1 skipped (no model configured).

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/IOnnxSession.cs src/Photobooth.Web/Infrastructure/Matting/OnnxSession.cs src/Photobooth.Tests/Matting/OnnxSessionTests.cs src/Photobooth.Tests/Photobooth.Tests.csproj
git commit -m "feat(matting): add ONNX session wrapper with skippable integration test"
```

---

## Task 6: Matte service (orchestration + cache)

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/IMatteService.cs`
- Create: `src/Photobooth.Web/Infrastructure/Matting/MatteService.cs`
- Test: `src/Photobooth.Tests/Matting/MatteServiceTests.cs`

`MatteService` ties together: load original (read-only) → resize-with-pad to `InferenceSize` → `model.WriteInputTensor` → `session.Run` → activation/clamp → unpad → upscale alpha to full res → optional guided filter → save L8 PNG to `MattesDirectory/{base}.png`. Inject `IOnnxSession` + `IMatteModel` so tests use a fake session returning a known matte.

- [ ] **Step 1: Create the interface**

Create `src/Photobooth.Web/Infrastructure/Matting/IMatteService.cs` with the `IMatteService` block from "Locked interface signatures".

- [ ] **Step 2: Write the failing test**

`src/Photobooth.Tests/Matting/MatteServiceTests.cs`:
```csharp
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Matting;

public class MatteServiceTests
{
    private sealed class FakeSession : IOnnxSession
    {
        // Returns left half = 1.0 (foreground), right half = 0.0 (background).
        public float[] Run(ReadOnlySpan<float> chwInput, int size)
        {
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    m[y * size + x] = x < size / 2 ? 1f : 0f;
            return m;
        }
    }

    private static (MatteService svc, string dir, string baseFile) Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_matte_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(dir, "images");
        var mattes = Path.Combine(dir, "matte");
        Directory.CreateDirectory(images);
        Directory.CreateDirectory(mattes);

        var baseFile = "20260608_120000.jpg";
        using (var src = new Image<Rgb24>(64, 40, new Rgb24(120, 120, 120)))
            src.SaveAsJpeg(Path.Combine(images, baseFile));

        var photoOpts = Options.Create(new PhotoboothOptions { ImagesDirectory = images, MattesDirectory = mattes });
        var matteOpts = Options.Create(new MattingOptions { Tier = MattingTier.Light, RefineWithGuidedFilter = false });
        var model = new OnnxMatteModel(matteOpts.Value.Active);
        var svc = new MatteService(new FakeSession(), model, photoOpts, matteOpts, NullLogger<MatteService>.Instance);
        return (svc, dir, baseFile);
    }

    [Fact]
    public async Task EnsureMatteAsync_Writes_Full_Resolution_L8_Matte()
    {
        var (svc, dir, baseFile) = Build();
        try
        {
            var path = await svc.EnsureMatteAsync(baseFile);
            Assert.True(File.Exists(path));
            using var matte = Image.Load<L8>(path);
            Assert.Equal(64, matte.Width);   // upscaled back to original
            Assert.Equal(40, matte.Height);
            // left side ~ opaque (255), right side ~ transparent (0)
            Assert.True(matte[4, 20].PackedValue > 200);
            Assert.True(matte[60, 20].PackedValue < 55);
            Assert.Equal(MatteStatus.Ready, svc.GetStatus(baseFile));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task EnsureMatteAsync_Is_Idempotent_When_Cached()
    {
        var (svc, dir, baseFile) = Build();
        try
        {
            var p1 = await svc.EnsureMatteAsync(baseFile);
            var firstWrite = File.GetLastWriteTimeUtc(p1);
            var p2 = await svc.EnsureMatteAsync(baseFile);
            Assert.Equal(p1, p2);
            Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(p2)); // not rewritten
        }
        finally { Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 3: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MatteServiceTests"`
Expected: FAIL — `MatteService` not defined.

- [ ] **Step 4: Implement `MatteService`**

`src/Photobooth.Web/Infrastructure/Matting/MatteService.cs`:
```csharp
using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Infrastructure.Matting;

public sealed class MatteService : IMatteService
{
    private readonly IOnnxSession _session;
    private readonly IMatteModel _model;
    private readonly PhotoboothOptions _photo;
    private readonly MattingOptions _matting;
    private readonly ILogger<MatteService> _logger;
    private readonly ConcurrentDictionary<string, MatteStatus> _status = new();

    public MatteService(
        IOnnxSession session,
        IMatteModel model,
        IOptions<PhotoboothOptions> photo,
        IOptions<MattingOptions> matting,
        ILogger<MatteService> logger)
    {
        _session = session;
        _model = model;
        _photo = photo.Value;
        _matting = matting.Value;
        _logger = logger;
    }

    public MatteStatus GetStatus(string baseFileName)
    {
        if (File.Exists(MattePath(baseFileName))) return MatteStatus.Ready;
        return _status.TryGetValue(baseFileName, out var s) ? s : MatteStatus.None;
    }

    private string MattePath(string baseFileName) =>
        Path.Combine(_photo.MattesDirectory, Path.ChangeExtension(baseFileName, ".png"));

    public async Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default)
    {
        var mattePath = MattePath(baseFileName);
        if (File.Exists(mattePath)) return mattePath;

        _status[baseFileName] = MatteStatus.Processing;
        try
        {
            var sourcePath = Path.Combine(_photo.ImagesDirectory, baseFileName);
            using var original = await Image.LoadAsync<Rgb24>(sourcePath, ct);
            int fullW = original.Width, fullH = original.Height;
            int s = _model.InputSize;

            // 1. Resize-with-pad into an s x s square (preserve aspect).
            double scale = Math.Min((double)s / fullW, (double)s / fullH);
            int rw = Math.Max(1, (int)Math.Round(fullW * scale));
            int rh = Math.Max(1, (int)Math.Round(fullH * scale));
            int padX = (s - rw) / 2, padY = (s - rh) / 2;

            using var square = new Image<Rgb24>(s, s, new Rgb24(0, 0, 0));
            using (var resized = original.Clone(c => c.Resize(rw, rh, KnownResamplers.Bicubic)))
                square.Mutate(c => c.DrawImage(resized, new Point(padX, padY), 1f));

            // 2. Inference.
            var input = new float[3 * s * s];
            _model.WriteInputTensor(square, input);
            var raw = _session.Run(input, s);

            // 3. Activation + clamp into a square float matte.
            var squareMatte = new float[s * s];
            for (int i = 0; i < raw.Length; i++)
            {
                float v = _model.OutputIsLogits ? Sigmoid(raw[i]) : raw[i];
                squareMatte[i] = Math.Clamp(v, 0f, 1f);
            }

            // 4. Crop the padded region, then upscale alpha to full resolution.
            var matteFull = UpscaleAlpha(squareMatte, s, padX, padY, rw, rh, fullW, fullH);

            // 5. Optional guided-filter refine against original luminance.
            if (_matting.RefineWithGuidedFilter)
            {
                var guide = Luminance(original);
                matteFull = GuidedFilter.Apply(guide, matteFull, fullW, fullH,
                    _matting.GuidedFilterRadius, _matting.GuidedFilterEpsilon);
            }

            // 6. Save as L8 grayscale PNG.
            using var outImg = new Image<L8>(fullW, fullH);
            outImg.ProcessPixelRows(acc =>
            {
                for (int y = 0; y < fullH; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (int x = 0; x < fullW; x++)
                        row[x] = new L8((byte)Math.Clamp(matteFull[y * fullW + x] * 255f, 0f, 255f));
                }
            });
            Directory.CreateDirectory(_photo.MattesDirectory);
            await outImg.SaveAsPngAsync(mattePath, ct);

            _status[baseFileName] = MatteStatus.Ready;
            _logger.LogInformation("Computed matte for {File} ({W}x{H})", baseFileName, fullW, fullH);
            return mattePath;
        }
        catch (Exception ex)
        {
            _status[baseFileName] = MatteStatus.Failed;
            _logger.LogError(ex, "Matte computation failed for {File}", baseFileName);
            throw;
        }
    }

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-x));

    private static float[] Luminance(Image<Rgb24> img)
    {
        int w = img.Width, h = img.Height;
        var lum = new float[w * h];
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < h; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < w; x++)
                {
                    var p = row[x];
                    lum[y * w + x] = (0.299f * p.R + 0.587f * p.G + 0.114f * p.B) / 255f;
                }
            }
        });
        return lum;
    }

    // Bilinear sample of the unpadded square matte region, mapped to full resolution.
    private static float[] UpscaleAlpha(float[] square, int s, int padX, int padY,
        int rw, int rh, int fullW, int fullH)
    {
        var outp = new float[fullW * fullH];
        for (int y = 0; y < fullH; y++)
        {
            float sy = padY + (y + 0.5f) / fullH * rh - 0.5f;
            for (int x = 0; x < fullW; x++)
            {
                float sx = padX + (x + 0.5f) / fullW * rw - 0.5f;
                outp[y * fullW + x] = Sample(square, s, sx, sy);
            }
        }
        return outp;
    }

    private static float Sample(float[] m, int s, float fx, float fy)
    {
        int x0 = Math.Clamp((int)MathF.Floor(fx), 0, s - 1);
        int y0 = Math.Clamp((int)MathF.Floor(fy), 0, s - 1);
        int x1 = Math.Clamp(x0 + 1, 0, s - 1);
        int y1 = Math.Clamp(y0 + 1, 0, s - 1);
        float dx = Math.Clamp(fx - x0, 0f, 1f), dy = Math.Clamp(fy - y0, 0f, 1f);
        float top = m[y0 * s + x0] * (1 - dx) + m[y0 * s + x1] * dx;
        float bot = m[y1 * s + x0] * (1 - dx) + m[y1 * s + x1] * dx;
        return top * (1 - dy) + bot * dy;
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MatteServiceTests"`
Expected: PASS (2 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/IMatteService.cs src/Photobooth.Web/Infrastructure/Matting/MatteService.cs src/Photobooth.Tests/Matting/MatteServiceTests.cs
git commit -m "feat(matting): add matte service (inference orchestration + L8 cache)"
```

---

## Task 7: Matte queue + background worker

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/IMatteQueue.cs`
- Create: `src/Photobooth.Web/Infrastructure/Matting/MatteQueue.cs`
- Create: `src/Photobooth.Web/Infrastructure/Matting/MatteQueueWorker.cs`
- Test: `src/Photobooth.Tests/Matting/MatteQueueTests.cs`

- [ ] **Step 1: Create the interface**

Create `src/Photobooth.Web/Infrastructure/Matting/IMatteQueue.cs` with the `IMatteQueue` block from "Locked interface signatures".

- [ ] **Step 2: Write the failing test**

`src/Photobooth.Tests/Matting/MatteQueueTests.cs`:
```csharp
using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class MatteQueueTests
{
    [Fact]
    public async Task Enqueue_Sets_Pending_And_Is_Dequeued()
    {
        var q = new MatteQueue();
        q.Enqueue("a.jpg");
        Assert.Equal(MatteJobState.Pending, q.GetState("a.jpg"));

        using var cts = new CancellationTokenSource();
        var received = new List<string>();
        var consume = Task.Run(async () =>
        {
            await foreach (var item in q.DequeueAllAsync(cts.Token))
            {
                received.Add(item);
                cts.Cancel();
            }
        });
        try { await consume; } catch (OperationCanceledException) { }
        Assert.Contains("a.jpg", received);
    }

    [Fact]
    public void GetState_Unknown_For_New_File() =>
        Assert.Equal(MatteJobState.Unknown, new MatteQueue().GetState("nope.jpg"));
}
```

- [ ] **Step 3: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MatteQueueTests"`
Expected: FAIL — `MatteQueue` not defined.

- [ ] **Step 4: Implement `MatteQueue`**

`src/Photobooth.Web/Infrastructure/Matting/MatteQueue.cs`:
```csharp
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Photobooth.Web.Infrastructure.Matting;

public sealed class MatteQueue : IMatteQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, MatteJobState> _state = new();

    public void Enqueue(string baseFileName)
    {
        _state[baseFileName] = MatteJobState.Pending;
        _channel.Writer.TryWrite(baseFileName);
    }

    public MatteJobState GetState(string baseFileName) =>
        _state.TryGetValue(baseFileName, out var s) ? s : MatteJobState.Unknown;

    public void SetState(string baseFileName, MatteJobState state) => _state[baseFileName] = state;

    public IAsyncEnumerable<string> DequeueAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}
```

- [ ] **Step 5: Implement the worker**

`src/Photobooth.Web/Infrastructure/Matting/MatteQueueWorker.cs`:
```csharp
namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>Single-threaded consumer: computes one matte at a time to protect a 2-core box.</summary>
public sealed class MatteQueueWorker : BackgroundService
{
    private readonly IMatteQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MatteQueueWorker> _logger;

    public MatteQueueWorker(IMatteQueue queue, IServiceScopeFactory scopeFactory, ILogger<MatteQueueWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var baseFile in _queue.DequeueAllAsync(stoppingToken))
        {
            _queue.SetState(baseFile, MatteJobState.Processing);
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var matte = scope.ServiceProvider.GetRequiredService<IMatteService>();
                await matte.EnsureMatteAsync(baseFile, stoppingToken);
                _queue.SetState(baseFile, MatteJobState.Done);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _queue.SetState(baseFile, MatteJobState.Failed);
                _logger.LogError(ex, "Background matte job failed for {File}", baseFile);
            }
        }
    }
}
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~MatteQueueTests"`
Expected: PASS (2 tests).

- [ ] **Step 7: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/IMatteQueue.cs src/Photobooth.Web/Infrastructure/Matting/MatteQueue.cs src/Photobooth.Web/Infrastructure/Matting/MatteQueueWorker.cs src/Photobooth.Tests/Matting/MatteQueueTests.cs
git commit -m "feat(matting): add matte job queue and background worker"
```

---

## Task 8: Image variants (naming + effective-file resolver) + repo filtering

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Images/ImageVariants.cs`
- Modify: `src/Photobooth.Web/Infrastructure/Storage/FileSystemImageRepository.cs:33-38`
- Test: `src/Photobooth.Tests/Images/ImageVariantsTests.cs`

- [ ] **Step 1: Write the failing test**

`src/Photobooth.Tests/Images/ImageVariantsTests.cs`:
```csharp
using Photobooth.Web.Infrastructure.Images;
namespace Photobooth.Tests.Images;

public class ImageVariantsTests
{
    [Fact]
    public void CompositeFileName_Appends_Bg_Suffix() =>
        Assert.Equal("20260608_120000__bg.jpg", ImageVariants.CompositeFileName("20260608_120000.jpg"));

    [Fact]
    public void IsComposite_Detects_Suffix()
    {
        Assert.True(ImageVariants.IsComposite("20260608_120000__bg.jpg"));
        Assert.False(ImageVariants.IsComposite("20260608_120000.jpg"));
    }

    [Fact]
    public void EffectiveFileName_Prefers_Composite_When_Present()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_var_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var baseFile = "20260608_120000.jpg";
            File.WriteAllText(Path.Combine(dir, baseFile), "x");
            Assert.Equal(baseFile, ImageVariants.EffectiveFileName(baseFile, dir));

            File.WriteAllText(Path.Combine(dir, ImageVariants.CompositeFileName(baseFile)), "x");
            Assert.Equal("20260608_120000__bg.jpg", ImageVariants.EffectiveFileName(baseFile, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~ImageVariantsTests"`
Expected: FAIL — `ImageVariants` not defined.

- [ ] **Step 3: Implement `ImageVariants`**

`src/Photobooth.Web/Infrastructure/Images/ImageVariants.cs`:
```csharp
namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Sibling-file convention for composited variants. The active composite for a
/// capture is "{base}__bg.jpg" in the same images directory; its existence means
/// "a background is applied". The original "{base}.jpg" is never modified.
/// </summary>
public static class ImageVariants
{
    public const string CompositeSuffix = "__bg";

    public static string CompositeFileName(string baseFileName)
    {
        var name = Path.GetFileNameWithoutExtension(baseFileName);
        return $"{name}{CompositeSuffix}.jpg";
    }

    public static bool IsComposite(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName).EndsWith(CompositeSuffix, StringComparison.Ordinal);

    /// <summary>The filename print/share/gallery should use: composite if it exists, else the original.</summary>
    public static string EffectiveFileName(string baseFileName, string imagesDirectory)
    {
        var composite = CompositeFileName(baseFileName);
        return File.Exists(Path.Combine(imagesDirectory, composite)) ? composite : baseFileName;
    }
}
```

- [ ] **Step 4: Exclude composites from the gallery listing**

In `src/Photobooth.Web/Infrastructure/Storage/FileSystemImageRepository.cs`, change the `.Where(...)` in `GetAllFileNamesAsync` (currently line ~36) to also drop composites. Replace:
```csharp
                .Where(f => f is not null)
```
with:
```csharp
                .Where(f => f is not null && !Photobooth.Web.Infrastructure.Images.ImageVariants.IsComposite(f))
```

- [ ] **Step 5: Add a repo regression test**

Append to `src/Photobooth.Tests/Images/ImageVariantsTests.cs` a new class:
```csharp
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Storage;

namespace Photobooth.Tests.Images;

public class RepositoryVariantFilterTests
{
    [Fact]
    public async Task GetAllFileNames_Excludes_Composites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_repo_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "20260608_120000.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "20260608_120000__bg.jpg"), "x");
            var repo = new FileSystemImageRepository(
                Options.Create(new PhotoboothOptions { ImagesDirectory = dir }),
                NullLogger<FileSystemImageRepository>.Instance);

            var files = await repo.GetAllFileNamesAsync();

            Assert.Contains("20260608_120000.jpg", files);
            Assert.DoesNotContain("20260608_120000__bg.jpg", files);
        }
        finally { Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~ImageVariantsTests|FullyQualifiedName~RepositoryVariantFilterTests"`
Expected: PASS (4 tests).

- [ ] **Step 7: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Images/ImageVariants.cs src/Photobooth.Web/Infrastructure/Storage/FileSystemImageRepository.cs src/Photobooth.Tests/Images/ImageVariantsTests.cs
git commit -m "feat(gallery): add composite-variant naming and exclude variants from listing"
```

---

## Task 9: Background catalog + selection store

**Files:**
- Create: `src/Photobooth.Web/Features/Backgrounds/IBackgroundCatalog.cs`
- Create: `src/Photobooth.Web/Features/Backgrounds/BackgroundCatalog.cs`
- Create: `src/Photobooth.Web/Features/Backgrounds/IBackgroundSelectionStore.cs`
- Create: `src/Photobooth.Web/Features/Backgrounds/BackgroundSelectionStore.cs`
- Modify: `src/Photobooth.Shared/ApiModels.cs` (add `BackgroundInfo`, `ApplyBackgroundRequest`, `MatteStatusResponse`)
- Test: `src/Photobooth.Tests/Backgrounds/BackgroundCatalogTests.cs`

- [ ] **Step 1: Add the shared DTOs**

Append to `src/Photobooth.Shared/ApiModels.cs` the `BackgroundInfo`, `ApplyBackgroundRequest`, and `MatteStatusResponse` records from "Locked interface signatures". Also add `EnableBackgrounds` to `ClientConfig`:
```csharp
    public required bool EnableBackgrounds { get; init; }
```

- [ ] **Step 2: Write the failing test**

`src/Photobooth.Tests/Backgrounds/BackgroundCatalogTests.cs`:
```csharp
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
namespace Photobooth.Tests.Backgrounds;

public class BackgroundCatalogTests
{
    private static (string dir, BackgroundCatalog cat) Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_bg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var opts = Options.Create(new PhotoboothOptions { BackgroundsDirectory = dir });
        return (dir, new BackgroundCatalog(opts, NullLogger<BackgroundCatalog>.Instance));
    }

    [Fact]
    public void List_Returns_Image_Files_With_Urls()
    {
        var (dir, cat) = Build();
        try
        {
            File.WriteAllText(Path.Combine(dir, "beach.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x"); // ignored
            var list = cat.List();
            Assert.Single(list);
            Assert.Equal("beach.jpg", list[0].Id);
            Assert.Equal("/api/backgrounds/beach.jpg/thumb", list[0].ThumbnailUrl);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ResolveFullPath_Rejects_Traversal()
    {
        var (dir, cat) = Build();
        try { Assert.Null(cat.ResolveFullPath("../secret.jpg")); }
        finally { Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 3: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~BackgroundCatalogTests"`
Expected: FAIL — types not defined.

- [ ] **Step 4: Create the interfaces**

Create `IBackgroundCatalog.cs` and `IBackgroundSelectionStore.cs` from "Locked interface signatures".

- [ ] **Step 5: Implement `BackgroundCatalog`**

`src/Photobooth.Web/Features/Backgrounds/BackgroundCatalog.cs`:
```csharp
using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Features.Backgrounds;

public sealed class BackgroundCatalog : IBackgroundCatalog
{
    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp" };
    private readonly PhotoboothOptions _options;
    private readonly ILogger<BackgroundCatalog> _logger;

    public BackgroundCatalog(IOptions<PhotoboothOptions> options, ILogger<BackgroundCatalog> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public IReadOnlyList<BackgroundInfo> List()
    {
        var dir = _options.BackgroundsDirectory;
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(Path.GetFileName)
            .Where(f => f is not null)
            .Cast<string>()
            .OrderBy(f => f)
            .Select(f => new BackgroundInfo
            {
                Id = f,
                Name = Path.GetFileNameWithoutExtension(f),
                ThumbnailUrl = $"/api/backgrounds/{Uri.EscapeDataString(f)}/thumb",
            })
            .ToList();
    }

    public string? ResolveFullPath(string id)
    {
        var sanitized = Path.GetFileName(id);
        if (string.IsNullOrEmpty(sanitized) || sanitized != id) return null;
        var path = Path.GetFullPath(Path.Combine(_options.BackgroundsDirectory, sanitized));
        return File.Exists(path) ? path : null;
    }
}
```

- [ ] **Step 6: Implement `BackgroundSelectionStore`**

`src/Photobooth.Web/Features/Backgrounds/BackgroundSelectionStore.cs`:
```csharp
using System.Text.Json;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Features.Backgrounds;

/// <summary>Records the currently-applied backdrop id per capture as a JSON sidecar.</summary>
public sealed class BackgroundSelectionStore : IBackgroundSelectionStore
{
    private sealed record Selection(string BackgroundId);
    private readonly string _dir;

    public BackgroundSelectionStore(IOptions<PhotoboothOptions> options) =>
        _dir = Path.Combine(options.Value.DataDirectory, "backgrounds");

    private string PathFor(string baseFileName) =>
        Path.Combine(_dir, Path.ChangeExtension(Path.GetFileName(baseFileName), ".json"));

    public void Save(string baseFileName, string backgroundId)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathFor(baseFileName), JsonSerializer.Serialize(new Selection(backgroundId)));
    }

    public string? Read(string baseFileName)
    {
        var p = PathFor(baseFileName);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<Selection>(File.ReadAllText(p))?.BackgroundId; }
        catch { return null; }
    }

    public void Delete(string baseFileName)
    {
        var p = PathFor(baseFileName);
        if (File.Exists(p)) File.Delete(p);
    }
}
```

- [ ] **Step 7: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~BackgroundCatalogTests"`
Expected: PASS (2 tests).

- [ ] **Step 8: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/ src/Photobooth.Shared/ApiModels.cs src/Photobooth.Tests/Backgrounds/
git commit -m "feat(backgrounds): add backdrop catalog and selection store"
```

---

## Task 10: Compositing service

**Files:**
- Create: `src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs`
- Create: `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs`
- Test: `src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs`

`ApplyAsync`: requires the matte to exist (await `IMatteService.EnsureMatteAsync`), loads original + matte + backdrop, aspect-fills the backdrop to the original canvas, composites `out = original·α + backdrop·(1−α)`, writes `{base}__bg.jpg` into `ImagesDirectory` + regenerates its thumb/display, saves the selection sidecar. `RemoveAsync`: deletes composite + its thumb/display + sidecar.

- [ ] **Step 1: Create the interface**

Create `src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs` from "Locked interface signatures".

- [ ] **Step 2: Write the failing test**

`src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs`:
```csharp
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Backgrounds;

public class CompositingServiceTests
{
    private sealed class StubMatteService : IMatteService
    {
        private readonly string _mattesDir;
        public StubMatteService(string mattesDir) => _mattesDir = mattesDir;
        public MatteStatus GetStatus(string b) => MatteStatus.Ready;
        public Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default)
        {
            // Matte: left column opaque (255), right column transparent (0). 2x1 image.
            var path = Path.Combine(_mattesDir, Path.ChangeExtension(baseFileName, ".png"));
            Directory.CreateDirectory(_mattesDir);
            using var m = new Image<L8>(2, 1);
            m[0, 0] = new L8(255); m[1, 0] = new L8(0);
            m.SaveAsPng(path);
            return Task.FromResult(path);
        }
    }

    [Fact]
    public async Task ApplyAsync_Composites_Foreground_Over_Backdrop()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb_comp_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images");
        var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display");
        var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data");
        var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(2, 1)) { orig[0, 0] = new Rgb24(255, 0, 0); orig[1, 0] = new Rgb24(255, 0, 0); orig.SaveAsJpeg(Path.Combine(images, baseFile)); }
            using (var bg = new Image<Rgb24>(2, 1)) { bg[0, 0] = new Rgb24(0, 0, 255); bg[1, 0] = new Rgb24(0, 0, 255); bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg")); }

            var photo = Options.Create(new PhotoboothOptions
            {
                ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display,
                MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds,
                ThumbnailWidth = 500, DisplayWidth = 1920,
            });
            var imageService = new ImageService(photo, NullLogger<ImageService>.Instance);
            var catalog = new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance);
            var store = new BackgroundSelectionStore(photo);
            var svc = new CompositingService(new StubMatteService(mattes), catalog, store, imageService, photo, NullLogger<CompositingService>.Instance);

            await svc.ApplyAsync(baseFile, "blue.jpg");

            var compositePath = Path.Combine(images, ImageVariants.CompositeFileName(baseFile));
            Assert.True(File.Exists(compositePath));
            using var result = Image.Load<Rgb24>(compositePath);
            // left pixel alpha=1 => original red; right pixel alpha=0 => backdrop blue (JPEG tolerance)
            Assert.True(result[0, 0].R > 200 && result[0, 0].B < 60);
            Assert.True(result[1, 0].B > 200 && result[1, 0].R < 60);
            Assert.Equal("blue.jpg", store.Read(baseFile));
            Assert.True(File.Exists(Path.Combine(images, baseFile))); // original untouched
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RemoveAsync_Deletes_Composite_And_Sidecar()
    {
        // Arrange via ApplyAsync, then Remove. (Reuses the setup helper inline.)
        var root = Path.Combine(Path.GetTempPath(), "pb_comp_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images"); var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display"); var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data"); var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(2, 1, new Rgb24(255, 0, 0))) orig.SaveAsJpeg(Path.Combine(images, baseFile));
            using (var bg = new Image<Rgb24>(2, 1, new Rgb24(0, 0, 255))) bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg"));
            var photo = Options.Create(new PhotoboothOptions { ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display, MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds });
            var imageService = new ImageService(photo, NullLogger<ImageService>.Instance);
            var store = new BackgroundSelectionStore(photo);
            var svc = new CompositingService(new StubMatteService(mattes), new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance), store, imageService, photo, NullLogger<CompositingService>.Instance);
            await svc.ApplyAsync(baseFile, "blue.jpg");

            await svc.RemoveAsync(baseFile);

            Assert.False(File.Exists(Path.Combine(images, ImageVariants.CompositeFileName(baseFile))));
            Assert.Null(store.Read(baseFile));
        }
        finally { Directory.Delete(root, true); }
    }
}
```

- [ ] **Step 3: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~CompositingServiceTests"`
Expected: FAIL — `CompositingService` not defined.

- [ ] **Step 4: Implement `CompositingService`**

`src/Photobooth.Web/Features/Backgrounds/CompositingService.cs`:
```csharp
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Features.Backgrounds;

public sealed class CompositingService : ICompositingService
{
    private readonly IMatteService _matte;
    private readonly IBackgroundCatalog _catalog;
    private readonly IBackgroundSelectionStore _store;
    private readonly IImageService _imageService;
    private readonly PhotoboothOptions _options;
    private readonly ILogger<CompositingService> _logger;

    public CompositingService(
        IMatteService matte,
        IBackgroundCatalog catalog,
        IBackgroundSelectionStore store,
        IImageService imageService,
        IOptions<PhotoboothOptions> options,
        ILogger<CompositingService> logger)
    {
        _matte = matte;
        _catalog = catalog;
        _store = store;
        _imageService = imageService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task ApplyAsync(string baseFileName, string backgroundId, CancellationToken ct = default)
    {
        var backdropPath = _catalog.ResolveFullPath(backgroundId)
            ?? throw new FileNotFoundException($"Background not found: {backgroundId}");
        var mattePath = await _matte.EnsureMatteAsync(baseFileName, ct);
        var originalPath = Path.Combine(_options.ImagesDirectory, baseFileName);

        using var original = await Image.LoadAsync<Rgb24>(originalPath, ct);
        int w = original.Width, h = original.Height;

        using var matte = await Image.LoadAsync<L8>(mattePath, ct);
        if (matte.Width != w || matte.Height != h)
            matte.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var backdrop = await Image.LoadAsync<Rgb24>(backdropPath, ct);
        // Aspect-fill (cover) the backdrop to the original canvas.
        backdrop.Mutate(c => c.Resize(new ResizeOptions
        {
            Size = new Size(w, h),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));

        using var composite = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float a = matte[x, y].PackedValue / 255f;
                var fg = original[x, y];
                var bg = backdrop[x, y];
                composite[x, y] = new Rgb24(
                    (byte)(fg.R * a + bg.R * (1 - a)),
                    (byte)(fg.G * a + bg.G * (1 - a)),
                    (byte)(fg.B * a + bg.B * (1 - a)));
            }
        }

        var compositeName = ImageVariants.CompositeFileName(baseFileName);
        var compositePath = Path.Combine(_options.ImagesDirectory, compositeName);
        await composite.SaveAsJpegAsync(compositePath, ct);

        // Regenerate derived images for the composite (same filename in their dirs).
        await _imageService.GenerateThumbnailAsync(compositePath, _options.ThumbnailWidth, ct);
        await _imageService.GenerateDisplayImageAsync(compositePath, _options.DisplayWidth, ct);

        _store.Save(baseFileName, backgroundId);
        _logger.LogInformation("Applied background {Bg} to {File}", backgroundId, baseFileName);
    }

    public Task RemoveAsync(string baseFileName, CancellationToken ct = default)
    {
        var compositeName = ImageVariants.CompositeFileName(baseFileName);
        foreach (var dir in new[] { _options.ImagesDirectory, _options.ThumbsDirectory, _options.DisplaysDirectory })
        {
            var p = Path.Combine(dir, compositeName);
            if (File.Exists(p)) File.Delete(p);
        }
        _store.Delete(baseFileName);
        _logger.LogInformation("Removed background from {File}", baseFileName);
        return Task.CompletedTask;
    }
}
```

Note: `original`/`backdrop`/`matte`/`composite` use ImageSharp's `Image<T>` indexer (`img[x, y]`) which is valid in v3 for small images; acceptable here. For very large images the indexer is slower but correctness is unaffected — optimization is out of scope for v1.

- [ ] **Step 5: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~CompositingServiceTests"`
Expected: PASS (2 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs src/Photobooth.Web/Features/Backgrounds/CompositingService.cs src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs
git commit -m "feat(backgrounds): add compositing service (alpha over backdrop)"
```

---

## Task 11: Model provisioner

**Files:**
- Create: `src/Photobooth.Web/Infrastructure/Matting/ModelProvisioner.cs`
- Test: `src/Photobooth.Tests/Matting/ModelProvisionerTests.cs`
- Modify: `src/Photobooth.Web/Configuration/MattingOptions.cs` (fill verified SHA-256 — see Step 6)

`ModelProvisioner.EnsureModelAsync(descriptor)`: if the model file exists in `ModelsDirectory`, verify its SHA-256 (when a hash is pinned) and return its path; if absent, download from `DownloadUrl`, verify SHA-256, save. Returns `null` on failure (caller disables matting). An injected `HttpMessageHandler` makes it testable offline.

- [ ] **Step 1: Write the failing test**

`src/Photobooth.Tests/Matting/ModelProvisionerTests.cs`:
```csharp
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class ModelProvisionerTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly byte[] _body;
        public StubHandler(byte[] body) => _body = body;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_body) });
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [Fact]
    public async Task Downloads_And_Verifies_When_Absent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        var body = Encoding.UTF8.GetBytes("fake-model-bytes");
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = Sha256Hex(body), InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var http = new HttpClient(new StubHandler(body));
            var prov = new ModelProvisioner(http, NullLogger<ModelProvisioner>.Instance);

            var path = await prov.EnsureModelAsync(d, dir);

            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            Assert.Equal(body, await File.ReadAllBytesAsync(path!));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Returns_Null_On_Hash_Mismatch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = "deadbeef", InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var http = new HttpClient(new StubHandler(Encoding.UTF8.GetBytes("bytes")));
            var prov = new ModelProvisioner(http, NullLogger<ModelProvisioner>.Instance);

            var path = await prov.EnsureModelAsync(d, dir);

            Assert.Null(path);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Uses_Existing_File_When_Hash_Empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_models_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "m.onnx"), "already-here");
        try
        {
            var d = new MatteModelDescriptor { ModelFileName = "m.onnx", DownloadUrl = "https://x/m.onnx", Sha256 = "", InputSize = 512, Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr };
            var prov = new ModelProvisioner(new HttpClient(new StubHandler([])), NullLogger<ModelProvisioner>.Instance);
            var path = await prov.EnsureModelAsync(d, dir);
            Assert.Equal(Path.Combine(dir, "m.onnx"), path);
        }
        finally { Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~ModelProvisionerTests"`
Expected: FAIL — `ModelProvisioner` not defined.

- [ ] **Step 3: Implement `ModelProvisioner`**

`src/Photobooth.Web/Infrastructure/Matting/ModelProvisioner.cs`:
```csharp
using System.Security.Cryptography;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// Ensures a model .onnx file is present and (when pinned) integrity-checked.
/// Downloads on first run; returns null on any failure so callers can disable matting.
/// </summary>
public sealed class ModelProvisioner
{
    private readonly HttpClient _http;
    private readonly ILogger<ModelProvisioner> _logger;

    public ModelProvisioner(HttpClient http, ILogger<ModelProvisioner> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<string?> EnsureModelAsync(MatteModelDescriptor d, string modelsDirectory, CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(modelsDirectory);
            var path = Path.Combine(modelsDirectory, d.ModelFileName);

            if (File.Exists(path))
            {
                if (string.IsNullOrEmpty(d.Sha256) || await HashMatchesAsync(path, d.Sha256, ct))
                    return path;
                _logger.LogWarning("Model {File} present but SHA-256 mismatch; re-downloading.", d.ModelFileName);
            }

            _logger.LogInformation("Downloading model {File} from {Url}", d.ModelFileName, d.DownloadUrl);
            var bytes = await _http.GetByteArrayAsync(d.DownloadUrl, ct);

            if (!string.IsNullOrEmpty(d.Sha256))
            {
                var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (!string.Equals(actual, d.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogError("Model {File} SHA-256 mismatch (expected {Exp}, got {Act}).", d.ModelFileName, d.Sha256, actual);
                    return null;
                }
            }

            await File.WriteAllBytesAsync(path, bytes, ct);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Model provisioning failed for {File}", d.ModelFileName);
            return null;
        }
    }

    private static async Task<bool> HashMatchesAsync(string path, string expected, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        return string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~ModelProvisionerTests"`
Expected: PASS (3 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Infrastructure/Matting/ModelProvisioner.cs src/Photobooth.Tests/Matting/ModelProvisionerTests.cs
git commit -m "feat(matting): add model provisioner with SHA-256 verification"
```

- [ ] **Step 6: Record the verified SHA-256 hashes (manual, networked machine)**

On a machine with internet, download each model and capture its hash, then paste into `MattingOptions.High.Sha256` and `MattingOptions.Light.Sha256`:
```bash
curl -L -o /tmp/birefnet_lite.onnx "https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx"
sha256sum /tmp/birefnet_lite.onnx
curl -L -o /tmp/modnet_portrait.onnx "https://huggingface.co/DavG25/modnet-pretrained-models/resolve/main/models/modnet_photographic_portrait_matting.onnx"
sha256sum /tmp/modnet_portrait.onnx
```
Update the two `Sha256 = ""` values in `MattingOptions.cs` with the printed hashes (lowercase). If a URL has changed, also update `DownloadUrl`. Commit:
```bash
git add src/Photobooth.Web/Configuration/MattingOptions.cs
git commit -m "chore(matting): pin verified model SHA-256 hashes"
```

> If you cannot reach the network during implementation, leave `Sha256 = ""` (provisioner skips the check and trusts staged files) and create a follow-up to pin hashes before production. Note this in the PR.

---

## Task 12: API endpoints + capture/print/QR/delete wiring

**Files:**
- Create: `src/Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs`
- Modify: `src/Photobooth.Web/Api/PhotoboothController.cs` (gallery effective URLs + flags; QR effective; config flag)
- Modify: `src/Photobooth.Web/Features/Printing/PrintService.cs:34` (effective file)
- Modify: `src/Photobooth.Web/Infrastructure/Images/ImageService.cs` (enqueue matte; delete artifacts)
- Modify: `src/Photobooth.Web/Infrastructure/Images/IImageService.cs` (no signature change; behaviour note)
- Modify: `src/Photobooth.Web/Program.cs` (DI + dirs + provisioner + map endpoints)
- Test: `src/Photobooth.Tests/Backgrounds/BackgroundEndpointsLogicTests.cs`

- [ ] **Step 1: Enqueue matte after capture + clean up on delete**

In `src/Photobooth.Web/Infrastructure/Images/ImageService.cs`:
- Add a constructor dependency on `IMatteQueue` and `Photobooth.Web.Infrastructure.Matting`:
```csharp
using Photobooth.Web.Infrastructure.Matting;
```
- Change the constructor to accept and store `IMatteQueue _matteQueue` (add parameter, assign field).
- At the end of `ProcessCapturedImageAsync`, before `return new ImageMetadata`, add:
```csharp
        // Kick off background matte computation (fire-and-forget; never blocks capture).
        _matteQueue.Enqueue(newFileName);
```
- In `DeleteImageAsync`, after deleting the display image, add hard-delete of derived greenscreen artifacts + revert sidecar:
```csharp
        // Greenscreen artifacts (all regenerable) — hard delete.
        var compositeName = ImageVariants.CompositeFileName(fileName);
        foreach (var derivedDir in new[] { _options.ImagesDirectory, _options.ThumbsDirectory, _options.DisplaysDirectory })
        {
            var cp = Path.Combine(derivedDir, compositeName);
            if (File.Exists(cp)) File.Delete(cp);
        }
        var mattePath = Path.Combine(_options.MattesDirectory, Path.ChangeExtension(fileName, ".png"));
        if (File.Exists(mattePath)) File.Delete(mattePath);
        var sidecar = Path.Combine(_options.DataDirectory, "backgrounds", Path.ChangeExtension(fileName, ".json"));
        if (File.Exists(sidecar)) File.Delete(sidecar);
```
(The existing `MatteServiceTests`/`CompositingServiceTests` construct `ImageService` directly — update those constructors to pass a stub queue. Add a tiny `sealed class NoopQueue : IMatteQueue { ... }` returning `Unknown`/no-op in the test files that build `ImageService`, OR pass `new MatteQueue()`. Use `new MatteQueue()` to avoid extra types.)

> Update the two test files from Task 10 that call `new ImageService(photo, NullLogger<ImageService>.Instance)` to `new ImageService(photo, new MatteQueue(), NullLogger<ImageService>.Instance)`.

- [ ] **Step 2: Effective file for print**

In `src/Photobooth.Web/Features/Printing/PrintService.cs`, replace the `imagePath` line (line ~34):
```csharp
        var imagePath = Path.Combine(_photoboothOptions.ImagesDirectory, imageFileName);
```
with:
```csharp
        var effective = Photobooth.Web.Infrastructure.Images.ImageVariants.EffectiveFileName(
            imageFileName, _photoboothOptions.ImagesDirectory);
        var imagePath = Path.Combine(_photoboothOptions.ImagesDirectory, effective);
```

- [ ] **Step 3: Write the failing logic test (effective gallery + QR)**

`src/Photobooth.Tests/Backgrounds/BackgroundEndpointsLogicTests.cs`:
```csharp
using Photobooth.Web.Infrastructure.Images;
namespace Photobooth.Tests.Backgrounds;

public class BackgroundEndpointsLogicTests
{
    [Fact]
    public void Effective_File_Used_For_Share_And_Print()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_eff_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var baseFile = "20260608_120000.jpg";
            File.WriteAllText(Path.Combine(dir, baseFile), "x");
            Assert.Equal(baseFile, ImageVariants.EffectiveFileName(baseFile, dir));
            File.WriteAllText(Path.Combine(dir, ImageVariants.CompositeFileName(baseFile)), "x");
            Assert.Equal(ImageVariants.CompositeFileName(baseFile), ImageVariants.EffectiveFileName(baseFile, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
```

Run: `dotnet test src/Photobooth.Tests --filter "FullyQualifiedName~BackgroundEndpointsLogicTests"`
Expected: PASS (this validates the resolver the controller/print use; it should pass immediately since `ImageVariants` exists — it is a guard against regressions in the wiring below).

- [ ] **Step 4: Gallery returns effective URLs + flags; QR uses effective; config flag**

In `src/Photobooth.Web/Api/PhotoboothController.cs`:
- Add constructor dependencies: `IBackgroundSelectionStore selectionStore` (store it). Add `using Photobooth.Web.Features.Backgrounds;` and `using Photobooth.Web.Infrastructure.Images;`.
- In `GetConfig()`, add to the returned `ClientConfig`:
```csharp
            EnableBackgrounds = _options.EnableBackgrounds,
```
- Replace the `imageInfos` projection in `GetGallery()` with effective-aware projection:
```csharp
        var imageInfos = images.Select(img =>
        {
            var effective = ImageVariants.EffectiveFileName(img.FileName, _options.ImagesDirectory);
            var hasBg = effective != img.FileName;
            return new ImageInfo
            {
                FileName = img.FileName,
                CapturedAt = img.CapturedAt,
                ImageUrl = $"/api/images/{effective}",
                ThumbnailUrl = $"/api/thumbs/{effective}",
                DisplayUrl = $"/api/display/{effective}",
                HasBackground = hasBg,
                AppliedBackgroundId = hasBg ? _selectionStore.Read(img.FileName) : null,
            };
        }).ToList();
```
- In `GetQrCode`, resolve the effective file before generating the URL:
```csharp
    public ActionResult GetQrCode(string? fileName = null)
    {
        var effective = string.IsNullOrEmpty(fileName)
            ? fileName
            : ImageVariants.EffectiveFileName(fileName, _options.ImagesDirectory);
        var dataUrl = _qrCodeService.GenerateQrCodeDataUrl(effective);
        ...
    }
```

- [ ] **Step 5: Create the background endpoints**

`src/Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs`:
```csharp
using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;

namespace Photobooth.Web.Features.Backgrounds;

public static class BackgroundEndpoints
{
    public static void MapBackgroundEndpoints(this WebApplication app)
    {
        app.MapGet("/api/backgrounds", (IBackgroundCatalog catalog) => Results.Ok(catalog.List()))
           .AllowAnonymous();

        app.MapGet("/api/backgrounds/{id}", (string id, IBackgroundCatalog catalog) =>
        {
            var path = catalog.ResolveFullPath(id);
            return path is null ? Results.NotFound()
                : Results.File(File.OpenRead(path), ContentType(path), enableRangeProcessing: true);
        }).AllowAnonymous();

        app.MapGet("/api/backgrounds/{id}/thumb", async (string id, IBackgroundCatalog catalog, IImageService images) =>
        {
            var path = catalog.ResolveFullPath(id);
            if (path is null) return Results.NotFound();
            // Reuse display generation at thumbnail width into a temp stream.
            using var img = await SixLabors.ImageSharp.Image.LoadAsync(path);
            if (img.Width > 320) img.Mutate(c => c.Resize(320, 0));
            var ms = new MemoryStream();
            await img.SaveAsJpegAsync(ms);
            ms.Position = 0;
            return Results.File(ms, "image/jpeg");
        }).AllowAnonymous();

        app.MapPost("/api/images/{fileName}/background",
            async (string fileName, ApplyBackgroundRequest req, ICompositingService compositing,
                   IOptions<PhotoboothOptions> opts, IBackgroundSelectionStore store) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName || ImageVariants.IsComposite(fileName)) return Results.BadRequest("Invalid filename");
            await compositing.ApplyAsync(fileName, req.BackgroundId);
            return Results.Ok(BuildInfo(fileName, opts.Value, store));
        }).AllowAnonymous();

        app.MapDelete("/api/images/{fileName}/background",
            async (string fileName, ICompositingService compositing, IOptions<PhotoboothOptions> opts, IBackgroundSelectionStore store) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName) return Results.BadRequest("Invalid filename");
            await compositing.RemoveAsync(fileName);
            return Results.Ok(BuildInfo(fileName, opts.Value, store));
        }).AllowAnonymous();

        app.MapGet("/api/images/{fileName}/matte/status", (string fileName, IMatteService matte) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName) return Results.BadRequest("Invalid filename");
            return Results.Ok(new MatteStatusResponse { Status = matte.GetStatus(fileName).ToString().ToLowerInvariant() });
        }).AllowAnonymous();
    }

    private static ImageInfo BuildInfo(string baseFile, PhotoboothOptions opts, IBackgroundSelectionStore store)
    {
        var effective = ImageVariants.EffectiveFileName(baseFile, opts.ImagesDirectory);
        var hasBg = effective != baseFile;
        return new ImageInfo
        {
            FileName = baseFile,
            CapturedAt = ImageMetadata.FromFileName(baseFile).CapturedAt,
            ImageUrl = $"/api/images/{effective}",
            ThumbnailUrl = $"/api/thumbs/{effective}",
            DisplayUrl = $"/api/display/{effective}",
            HasBackground = hasBg,
            AppliedBackgroundId = hasBg ? store.Read(baseFile) : null,
        };
    }

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };
}
```
Add `using SixLabors.ImageSharp.Processing;` at the top for `Mutate`/`Resize`.

- [ ] **Step 6: Wire DI, directories, provisioner, and endpoint mapping in `Program.cs`**

In `src/Photobooth.Web/Program.cs`:
- Add usings:
```csharp
using Photobooth.Web.Features.Backgrounds;
using Photobooth.Web.Infrastructure.Matting;
```
- Add the options binding next to the others:
```csharp
builder.Services.Configure<MattingOptions>(
    builder.Configuration.GetSection(MattingOptions.SectionName));
```
- Register matting + background services (after the existing feature-service registrations, line ~87):
```csharp
// Greenscreen / background replacement
builder.Services.AddSingleton<IMatteQueue, MatteQueue>();
builder.Services.AddHttpClient<ModelProvisioner>();
builder.Services.AddSingleton<IMatteModel>(sp =>
    new OnnxMatteModel(sp.GetRequiredService<IOptions<MattingOptions>>().Value.Active));
builder.Services.AddSingleton<IOnnxSession>(sp =>
{
    var matting = sp.GetRequiredService<IOptions<MattingOptions>>().Value;
    var provisioner = sp.GetRequiredService<ModelProvisioner>();
    var modelPath = provisioner
        .EnsureModelAsync(matting.Active, matting.ModelsDirectory).GetAwaiter().GetResult();
    if (modelPath is null)
        throw new InvalidOperationException("Matte model unavailable.");
    return new OnnxSession(modelPath);
});
builder.Services.AddScoped<IMatteService, MatteService>();
builder.Services.AddHostedService<MatteQueueWorker>();
builder.Services.AddSingleton<IBackgroundCatalog, BackgroundCatalog>();
builder.Services.AddSingleton<IBackgroundSelectionStore, BackgroundSelectionStore>();
builder.Services.AddScoped<ICompositingService, CompositingService>();
```

  Because matting must degrade gracefully (missing model ⇒ feature off, not a crash), wrap the `IOnnxSession`/dependent registrations so a provisioning failure disables the feature. Replace the block above with this guard-aware version:
```csharp
// Greenscreen / background replacement
var mattingOptions = builder.Configuration.GetSection(MattingOptions.SectionName).Get<MattingOptions>() ?? new MattingOptions();
string? resolvedModelPath = null;
if (mattingOptions.Enabled)
{
    using var http = new HttpClient();
    var provLogger = LoggerFactory.Create(b => b.AddConsole()).CreateLogger<ModelProvisioner>();
    resolvedModelPath = new ModelProvisioner(http, provLogger)
        .EnsureModelAsync(mattingOptions.Active, mattingOptions.ModelsDirectory).GetAwaiter().GetResult();
}
var backgroundsEnabled = mattingOptions.Enabled && resolvedModelPath is not null;

if (backgroundsEnabled)
{
    builder.Services.AddSingleton<IMatteQueue, MatteQueue>();
    builder.Services.AddSingleton<IMatteModel>(_ => new OnnxMatteModel(mattingOptions.Active));
    builder.Services.AddSingleton<IOnnxSession>(_ => new OnnxSession(resolvedModelPath!));
    builder.Services.AddScoped<IMatteService, MatteService>();
    builder.Services.AddHostedService<MatteQueueWorker>();
    builder.Services.AddSingleton<IBackgroundCatalog, BackgroundCatalog>();
    builder.Services.AddSingleton<IBackgroundSelectionStore, BackgroundSelectionStore>();
    builder.Services.AddScoped<ICompositingService, CompositingService>();
}
else
{
    // Feature off: provide a no-op queue so ImageService can depend on IMatteQueue unconditionally.
    builder.Services.AddSingleton<IMatteQueue, MatteQueue>();
    builder.Services.AddSingleton<IBackgroundSelectionStore, BackgroundSelectionStore>();
}
```
  Then make the client config reflect the real availability — set `_options.EnableBackgrounds` effectively via a singleton flag. Simplest: register the resolved flag and read it in the controller. Add:
```csharp
builder.Services.AddSingleton(new BackgroundsAvailability(backgroundsEnabled));
```
  Create `src/Photobooth.Web/Features/Backgrounds/BackgroundsAvailability.cs`:
```csharp
namespace Photobooth.Web.Features.Backgrounds;
public sealed record BackgroundsAvailability(bool Enabled);
```
  In `PhotoboothController`, inject `BackgroundsAvailability` and use `EnableBackgrounds = _options.EnableBackgrounds && _availability.Enabled` in `GetConfig()`.
- After `Directory.CreateDirectory(options.DataDirectory);` (line ~98), add:
```csharp
Directory.CreateDirectory(options.BackgroundsDirectory);
Directory.CreateDirectory(options.MattesDirectory);
```
- After `app.MapImageEndpoints();` (line ~132), add:
```csharp
if (backgroundsEnabled)
    app.MapBackgroundEndpoints();
```

- [ ] **Step 7: Build the whole solution + run the full test suite**

Run: `dotnet build Photobooth.slnx`
Expected: Build succeeded, **0 warnings** (fix any introduced).
Run: `dotnet test src/Photobooth.Tests`
Expected: all tests PASS (1 skipped: `OnnxSessionTests`).

- [ ] **Step 8: Commit**

```bash
git add src/Photobooth.Web src/Photobooth.Shared src/Photobooth.Tests
git commit -m "feat(backgrounds): add API endpoints and wire matting into capture/print/QR/delete"
```

---

## Task 13: Client — background picker + result/lightbox wiring

**Files:**
- Modify: `src/Photobooth.Shared/ImageInfo.cs` (add fields)
- Modify: `src/Photobooth.Client/Services/PhotoboothApiClient.cs`
- Create: `src/Photobooth.Client/Components/BackgroundPicker.razor`
- Modify: `src/Photobooth.Client/Components/ResultScreen.razor`
- Modify: `src/Photobooth.Client/Components/ImageLightbox.razor`
- Modify: `src/Photobooth.Client/wwwroot/locales/de.json`, `en.json`

UI is verified manually (Task 14); no automated Blazor tests (no bUnit dependency in this project).

- [ ] **Step 1: Add the `ImageInfo` fields**

In `src/Photobooth.Shared/ImageInfo.cs`, add to the record:
```csharp
    public bool HasBackground { get; init; }
    public string? AppliedBackgroundId { get; init; }
```
(Non-`required` so existing construction sites compile; defaults are fine.)

- [ ] **Step 2: Add API client methods**

In `src/Photobooth.Client/Services/PhotoboothApiClient.cs`, add:
```csharp
    public async Task<IReadOnlyList<BackgroundInfo>> GetBackgroundsAsync()
    {
        try { return await _http.GetFromJsonAsync<List<BackgroundInfo>>("api/backgrounds") ?? new(); }
        catch { return new List<BackgroundInfo>(); }
    }

    public async Task<ImageInfo?> ApplyBackgroundAsync(string fileName, string backgroundId)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync(
                $"api/images/{Uri.EscapeDataString(fileName)}/background",
                new ApplyBackgroundRequest { BackgroundId = backgroundId });
            return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<ImageInfo>() : null;
        }
        catch { return null; }
    }

    public async Task<ImageInfo?> RemoveBackgroundAsync(string fileName)
    {
        try
        {
            var resp = await _http.DeleteAsync($"api/images/{Uri.EscapeDataString(fileName)}/background");
            return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<ImageInfo>() : null;
        }
        catch { return null; }
    }

    public async Task<string?> GetMatteStatusAsync(string fileName)
    {
        try
        {
            var r = await _http.GetFromJsonAsync<MatteStatusResponse>(
                $"api/images/{Uri.EscapeDataString(fileName)}/matte/status");
            return r?.Status;
        }
        catch { return null; }
    }
```
Add `using System.Net.Http.Json;` if not present (it is).

- [ ] **Step 3: Create `BackgroundPicker.razor`**

`src/Photobooth.Client/Components/BackgroundPicker.razor`:
```razor
@inject PhotoboothApiClient Api

<MudDialog>
    <DialogContent>
        @if (_busy)
        {
            <div class="bg-picker-busy">
                <MudProgressCircular Color="Color.Primary" Indeterminate="true" Size="Size.Large" />
                <MudText Class="mt-3">@L["background.applying"]</MudText>
            </div>
        }
        else
        {
            <div class="bg-picker-grid">
                <div class="bg-tile @(SelectedId is null ? "selected" : "")" @onclick="ApplyOriginal">
                    <MudIcon Icon="@Icons.Material.Filled.HideImage" Size="Size.Large" />
                    <span>@L["background.original"]</span>
                </div>
                @foreach (var bg in _backgrounds)
                {
                    var id = bg.Id;
                    <div class="bg-tile @(SelectedId == id ? "selected" : "")" @onclick="() => Apply(id)">
                        <img src="@bg.ThumbnailUrl" alt="@bg.Name" loading="lazy" />
                    </div>
                }
            </div>
        }
    </DialogContent>
    <DialogActions>
        <MudButton OnClick="Cancel">@L["common.close"]</MudButton>
    </DialogActions>
</MudDialog>

@code {
    [CascadingParameter] private IMudDialogInstance MudDialog { get; set; } = default!;
    [Parameter] public string FileName { get; set; } = "";
    [Parameter] public string? SelectedId { get; set; }

    private List<BackgroundInfo> _backgrounds = new();
    private bool _busy;

    protected override async Task OnInitializedAsync() =>
        _backgrounds = (await Api.GetBackgroundsAsync()).ToList();

    private async Task Apply(string id)
    {
        _busy = true; StateHasChanged();
        var info = await Api.ApplyBackgroundAsync(FileName, id);
        MudDialog.Close(DialogResult.Ok(info));
    }

    private async Task ApplyOriginal()
    {
        _busy = true; StateHasChanged();
        var info = await Api.RemoveBackgroundAsync(FileName);
        MudDialog.Close(DialogResult.Ok(info));
    }

    private void Cancel() => MudDialog.Cancel();
}
```
(`L` is available via the existing localization pattern used by other components — confirm `@inject ILocalizationService L` is inherited through `_Imports.razor`; if other components inject it locally, add `@inject ILocalizationService L` here too, matching them.)

- [ ] **Step 4: Add the Background button to `ResultScreen.razor`**

Inject the dialog service and result image filename. In `src/Photobooth.Client/Components/ResultScreen.razor`:
- Add at top: `@inject IDialogService DialogService`
- Add a `[Parameter] public string? FileName { get; set; }` and a callback `[Parameter] public EventCallback<ImageInfo> OnBackgroundChanged { get; set; }`.
- Add a new button in the `MudButtonGroup` (after Gallery, gated by a new `[Parameter] public bool EnableBackgrounds { get; set; }`):
```razor
            @if (EnableBackgrounds)
            {
                <MudButton Variant="Variant.Filled" Color="Color.Info" OnClick="OpenBackgroundPicker">
                    <MudIcon Icon="@Icons.Material.Filled.Wallpaper" Class="mr-2" />
                    @L["common.background"]
                </MudButton>
            }
```
- Add the handler in `@code`:
```csharp
    private async Task OpenBackgroundPicker()
    {
        var parameters = new DialogParameters { ["FileName"] = FileName };
        var dialog = await DialogService.ShowAsync<BackgroundPicker>(L["common.background"], parameters);
        var result = await dialog.Result;
        if (!result.Canceled && result.Data is ImageInfo info)
            await OnBackgroundChanged.InvokeAsync(info);
    }
```
The parent (`Home.razor`) passes `FileName`, `EnableBackgrounds` (from `ClientConfig`), and handles `OnBackgroundChanged` by updating the displayed `ImageUrl` to `info.ImageUrl` (cache-bust with `?v={timestamp}`). Wire these in `Home.razor` where `<ResultScreen>` is used.

- [ ] **Step 5: Add the Background button to `ImageLightbox.razor`**

Mirror Step 4 inside `ImageLightbox.razor`'s `lightbox-actions`:
- Add `@inject IDialogService DialogService`, a `[Parameter] public bool EnableBackgrounds { get; set; }`.
- Button (before/after Print):
```razor
                    @if (EnableBackgrounds)
                    {
                        <MudButton Variant="Variant.Filled" Color="Color.Info"
                                   OnClick="@(() => OpenBackgroundPicker(currentImage))">
                            <MudIcon Icon="@Icons.Material.Filled.Wallpaper" Class="mr-2" />
                            @L["common.background"]
                        </MudButton>
                    }
```
- Handler:
```csharp
    private async Task OpenBackgroundPicker(ImageInfo image)
    {
        var parameters = new DialogParameters
        {
            ["FileName"] = image.FileName,
            ["SelectedId"] = image.AppliedBackgroundId,
        };
        var dialog = await DialogService.ShowAsync<BackgroundPicker>(L["common.background"], parameters);
        var result = await dialog.Result;
        if (!result.Canceled && result.Data is ImageInfo updated)
        {
            var idx = Images.ToList().FindIndex(i => i.FileName == updated.FileName);
            // Trigger a re-render with cache-busting display URL.
            _isLoading = true;
            StateHasChanged();
        }
    }
```
Pass `EnableBackgrounds` from `GalleryPanel.razor` → `ImageLightbox` (add the parameter on the `<ImageLightbox>` usage and on `GalleryPanel`'s own parameters, fed from `ClientConfig` in `Home.razor`).

- [ ] **Step 6: Add localization strings**

In `src/Photobooth.Client/wwwroot/locales/en.json`, add under the appropriate objects:
```json
  "common": { "background": "Background" },
  "background": { "original": "Original", "applying": "Applying background…" }
```
(Merge into the existing `common` object rather than duplicating it.) In `de.json`:
```json
  "common": { "background": "Hintergrund" },
  "background": { "original": "Original", "applying": "Hintergrund wird angewendet…" }
```

- [ ] **Step 7: Build the client**

Run: `dotnet build src/Photobooth.Client/Photobooth.Client.csproj`
Expected: Build succeeded, 0 warnings.

- [ ] **Step 8: Commit**

```bash
git add src/Photobooth.Client src/Photobooth.Shared/ImageInfo.cs
git commit -m "feat(client): add background picker on result screen and gallery lightbox"
```

---

## Task 14: Provisioning docs, .gitignore, end-to-end manual verification

**Files:**
- Modify: `.gitignore`
- Create: `docs/greenscreen-setup.md`
- Modify: `appsettings.json` already done (Task 2)

- [ ] **Step 1: Ignore model + matte + background data**

Append to `.gitignore`:
```gitignore
# Greenscreen models & generated artifacts
data/models/
data/matte/
data/backgrounds/
```

- [ ] **Step 2: Write the setup doc**

Create `docs/greenscreen-setup.md`:
```markdown
# Greenscreen (Background Replacement) — Operator Setup

## Models (offline ML matting)
Models are NOT committed. On first run with internet, the app downloads the
configured tier's model into `./data/models` and verifies its SHA-256.

For an air-gapped booth, stage the file manually:

| Tier | File | URL | SHA-256 |
|------|------|-----|---------|
| High (default) | `birefnet_lite.onnx` | https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx | <pinned in MattingOptions> |
| Light | `modnet_portrait.onnx` | https://huggingface.co/DavG25/modnet-pretrained-models/resolve/main/models/modnet_photographic_portrait_matting.onnx | <pinned in MattingOptions> |

Copy the `.onnx` file into `./data/models/` via USB. If the model is missing and
there is no network, the feature disables itself (the Background button is hidden).

## Choosing a tier
`appsettings.json` → `Photobooth.Matting.Tier`: `High` (BiRefNet-lite, best hair,
~3–8 s/photo) or `Light` (MODNet, ~0.5–1.5 s/photo) for low-powered boxes.

## Backdrops
Drop backdrop images (`.jpg/.png/.webp`) into `./data/backgrounds`. They appear in
the picker automatically. Guests choose "Original" to revert.
```

- [ ] **Step 3: End-to-end manual verification (dev mode)**

Run the app in development mode (mock camera) per the project's run instructions, with a model staged in `./data/models` and at least one backdrop in `./data/backgrounds`:
- Capture a photo → wait a few seconds → on the result screen, tap **Background** → pick a backdrop → confirm the subject appears over the new backdrop and the original is unchanged on disk (`./wwwroot/images/<ts>.jpg` untouched, `<ts>__bg.jpg` created).
- Open the gallery → lightbox → tap **Background** on a photo → swap backdrop → confirm it updates and a second swap is near-instant (matte cached).
- Pick **Original** → confirm composite removed, original shown.
- Print and QR on a backdropped photo → confirm they use the composite.
- Delete a backdropped photo → confirm composite + matte + sidecar removed and the original is soft-deleted.

Document the result of each check.

- [ ] **Step 4: Commit**

```bash
git add .gitignore docs/greenscreen-setup.md
git commit -m "docs(greenscreen): add operator setup and ignore model/artifact dirs"
```

---

## Self-Review (completed by author)

**Spec coverage:**
- Post-capture, non-destructive, original untouched → Tasks 6/10 (sibling composite; original only read). ✔
- Offline local matting (ONNX, CPU) → Tasks 1/5/6/12 (CPU-only package; provisioner offline path). ✔
- Tiered models (BiRefNet-lite / MODNet, configurable) → Task 2 (`MattingOptions.Tier`). ✔
- Guest swaps backdrop on result + lightbox → Task 13. ✔
- Composite prints + shares unchanged via effective-file resolver in synced images dir → Tasks 8/12. ✔
- Eager matte after capture → Task 12 Step 1 (enqueue). ✔
- Matte cache (instant swaps) → Task 6 (L8 PNG cache); Task 10 reuses it. ✔
- Guided-filter refine → Tasks 3/6. ✔
- Background catalog + "Original" option → Tasks 9/13. ✔
- Selection persistence (sidecar) → Task 9. ✔
- Provisioning (download + SHA-256, USB path, graceful disable) → Tasks 11/12/14. ✔
- Delete cleanup → Task 12 Step 1. ✔
- New test project + structured logging → Task 1; logging added in each service. ✔
- Live preview explicitly out of scope → not implemented (correct). ✔

**Placeholder scan:** Sha256 is intentionally empty until Task 11 Step 6 pins it (mechanism + fallback documented), not a silent TODO. No other placeholders.

**Type consistency:** `IMatteService.EnsureMatteAsync`/`GetStatus`, `IMatteQueue` members, `ImageVariants.CompositeFileName`/`EffectiveFileName`/`IsComposite`, `ICompositingService.ApplyAsync`/`RemoveAsync`, `ModelProvisioner.EnsureModelAsync`, and the shared DTOs are used with identical signatures across tasks. `ImageService` constructor gains one param (`IMatteQueue`) — Task 12 updates the two earlier test construction sites. ✔
