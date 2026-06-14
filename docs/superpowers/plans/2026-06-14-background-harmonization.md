# Background Harmonization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Harmonize the matted foreground to the chosen backdrop at composite time via Reinhard color transfer and light wrap, with operator-configurable defaults and per-image On/Off + strength controls (live low-res preview) in the background picker.

**Architecture:** Extract the alpha-blend loop in `CompositingService` into a pure, size-agnostic `Compose(fg, matte, bg, settings)` shared by full-res apply and a new low-res preview endpoint. Two effects (color match, light wrap) each gate on a master switch + per-effect switch + 0–1 strength. Defaults live in `PhotoboothOptions.Harmonization`, surfaced through `ClientConfig`; per-image settings travel in `ApplyBackgroundRequest` and persist in the selection sidecar.

**Tech Stack:** C# / .NET, SixLabors.ImageSharp (v2), Blazor WASM + MudBlazor, xUnit.

---

## File Structure

- **Create:** `src/Photobooth.Web/Features/Backgrounds/LabColor.cs` — pure RGB↔CIELAB conversion.
- **Create:** `src/Photobooth.Tests/Backgrounds/LabColorTests.cs` — LAB round-trip tests.
- **Modify:** `src/Photobooth.Shared/ApiModels.cs` — `HarmonizationSettings` record; extend `ApplyBackgroundRequest`, `ClientConfig`.
- **Modify:** `src/Photobooth.Web/Configuration/PhotoboothOptions.cs` — nested `HarmonizationOptions`.
- **Modify:** `src/Photobooth.Web/appsettings.json` — document defaults.
- **Modify:** `src/Photobooth.Web/Api/PhotoboothController.cs` — map defaults into `ClientConfig`.
- **Modify:** `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs` — `Compose`, harmonization in `ApplyAsync`, new `PreviewAsync`.
- **Modify:** `src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs` — signatures.
- **Modify:** `src/Photobooth.Web/Features/Backgrounds/BackgroundSelectionStore.cs` + `IBackgroundSelectionStore.cs` — persist settings.
- **Modify:** `src/Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs` — pass settings, add preview route.
- **Modify:** `src/Photobooth.Client/Services/PhotoboothApiClient.cs` — apply-with-settings, preview.
- **Modify:** `src/Photobooth.Client/Components/BackgroundPicker.razor` — controls + preview.
- **Modify:** `src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs` — update callers, new cases.

> **Locale note:** UI strings use `@L["..."]` localization keys (default language `de`). Add new keys to the same resource source the existing `background.*`/`common.*` keys live in (locate with `grep -rn "background.original" src/Photobooth.Client`). Add both `de` and `en` values mirroring existing entries.

---

## Task 1: Settings model in shared contracts

**Files:**
- Modify: `src/Photobooth.Shared/ApiModels.cs`
- Modify: `src/Photobooth.Shared/ImageInfo.cs`

- [ ] **Step 1: Add `HarmonizationSettings` and extend request/config**

In `src/Photobooth.Shared/ApiModels.cs`, add the record (place it just above `ApplyBackgroundRequest`):

```csharp
/// <summary>Foreground/background harmonization controls applied during compositing.</summary>
public sealed record HarmonizationSettings
{
    /// <summary>Master switch; when false, compositing is a plain alpha blend.</summary>
    public bool Enabled { get; init; } = true;
    public bool LightWrap { get; init; } = true;
    /// <summary>0..1.</summary>
    public double LightWrapStrength { get; init; } = 0.5;
    public bool ColorMatch { get; init; } = true;
    /// <summary>0..1.</summary>
    public double ColorMatchStrength { get; init; } = 0.5;
}
```

Replace `ApplyBackgroundRequest` with:

```csharp
/// <summary>Request body for applying a backdrop to a captured photo.</summary>
public sealed record ApplyBackgroundRequest
{
    public required string BackgroundId { get; init; }
    /// <summary>Null means "use server defaults".</summary>
    public HarmonizationSettings? Harmonization { get; init; }
}
```

In `ClientConfig`, add after `EnableBackgrounds`:

```csharp
    public HarmonizationSettings HarmonizationDefaults { get; init; } = new();
```

In `src/Photobooth.Shared/ImageInfo.cs`, add after `AppliedBackgroundId` (carries the last-applied per-image settings so the picker can restore sliders; null = none/legacy):

```csharp
    public HarmonizationSettings? Harmonization { get; init; }
```

- [ ] **Step 2: Build shared project**

Run: `dotnet build src/Photobooth.Shared`
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Photobooth.Shared/ApiModels.cs src/Photobooth.Shared/ImageInfo.cs
git commit -m "feat(harmonization): add HarmonizationSettings shared model"
```

---

## Task 2: Configuration options + ClientConfig mapping

**Files:**
- Modify: `src/Photobooth.Web/Configuration/PhotoboothOptions.cs`
- Modify: `src/Photobooth.Web/Api/PhotoboothController.cs:62-74`
- Modify: `src/Photobooth.Web/appsettings.json`

- [ ] **Step 1: Add nested options**

In `PhotoboothOptions.cs`, after the `MattesDirectory` property (before the closing brace), add:

```csharp
    /// <summary>Default foreground/background harmonization settings (operator-tunable).</summary>
    public HarmonizationOptions Harmonization { get; set; } = new();
}

/// <summary>Operator defaults for compositing harmonization. Strengths clamped to [0,1] when read.</summary>
public sealed class HarmonizationOptions
{
    public bool Enabled { get; set; } = true;
    public bool LightWrap { get; set; } = true;
    public double LightWrapStrength { get; set; } = 0.5;
    public bool ColorMatch { get; set; } = true;
    public double ColorMatchStrength { get; set; } = 0.5;

    /// <summary>Maps to the shared DTO with strengths clamped to [0,1].</summary>
    public HarmonizationSettings ToSettings() => new()
    {
        Enabled = Enabled,
        LightWrap = LightWrap,
        LightWrapStrength = Math.Clamp(LightWrapStrength, 0, 1),
        ColorMatch = ColorMatch,
        ColorMatchStrength = Math.Clamp(ColorMatchStrength, 0, 1),
    };
```

> Note: the snippet closes `PhotoboothOptions` with `}` then declares `HarmonizationOptions`. Add `using Photobooth.Shared;` at the top of the file if not already present.

- [ ] **Step 2: Surface defaults in ClientConfig**

In `PhotoboothController.cs`, inside `GetConfig`'s returned `ClientConfig` initializer, add after `EnableBackgrounds`:

```csharp
            HarmonizationDefaults = _options.Harmonization.ToSettings(),
```

- [ ] **Step 3: Document defaults in appsettings**

In `src/Photobooth.Web/appsettings.json`, inside the `"Photobooth"` section, add:

```json
    "Harmonization": {
      "Enabled": true,
      "LightWrap": true,
      "LightWrapStrength": 0.5,
      "ColorMatch": true,
      "ColorMatchStrength": 0.5
    }
```

(Add a comma after the preceding property so JSON stays valid.)

- [ ] **Step 4: Build web project**

Run: `dotnet build src/Photobooth.Web`
Expected: Build succeeded, 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Configuration/PhotoboothOptions.cs src/Photobooth.Web/Api/PhotoboothController.cs src/Photobooth.Web/appsettings.json
git commit -m "feat(harmonization): add operator defaults via PhotoboothOptions"
```

---

## Task 3: LAB color helper (TDD)

**Files:**
- Create: `src/Photobooth.Web/Features/Backgrounds/LabColor.cs`
- Test: `src/Photobooth.Tests/Backgrounds/LabColorTests.cs`

- [ ] **Step 1: Write the failing test**

Create `src/Photobooth.Tests/Backgrounds/LabColorTests.cs`:

```csharp
using Photobooth.Web.Features.Backgrounds;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace Photobooth.Tests.Backgrounds;

public class LabColorTests
{
    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(128, 64, 200)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    public void RgbToLab_RoundTrips_WithinTolerance(byte r, byte g, byte b)
    {
        var (L, a, bb) = LabColor.RgbToLab(new Rgb24(r, g, b));
        var back = LabColor.LabToRgb(L, a, bb);
        Assert.True(Math.Abs(back.R - r) <= 2, $"R {back.R} vs {r}");
        Assert.True(Math.Abs(back.G - g) <= 2, $"G {back.G} vs {g}");
        Assert.True(Math.Abs(back.B - b) <= 2, $"B {back.B} vs {b}");
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter LabColorTests`
Expected: FAIL — `LabColor` does not exist (compile error).

- [ ] **Step 3: Implement `LabColor`**

Create `src/Photobooth.Web/Features/Backgrounds/LabColor.cs`:

```csharp
using SixLabors.ImageSharp.PixelFormats;

namespace Photobooth.Web.Features.Backgrounds;

/// <summary>Pure sRGB &lt;-&gt; CIELAB (D65) conversion for color transfer.</summary>
internal static class LabColor
{
    // D65 reference white.
    private const double Xn = 95.047, Yn = 100.0, Zn = 108.883;

    public static (double L, double A, double B) RgbToLab(Rgb24 c)
    {
        double r = ToLinear(c.R / 255.0), g = ToLinear(c.G / 255.0), b = ToLinear(c.B / 255.0);
        double x = (r * 0.4124 + g * 0.3576 + b * 0.1805) * 100.0;
        double y = (r * 0.2126 + g * 0.7152 + b * 0.0722) * 100.0;
        double z = (r * 0.0193 + g * 0.1192 + b * 0.9505) * 100.0;
        double fx = F(x / Xn), fy = F(y / Yn), fz = F(z / Zn);
        return (116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    public static Rgb24 LabToRgb(double L, double A, double B)
    {
        double fy = (L + 16.0) / 116.0;
        double fx = fy + A / 500.0;
        double fz = fy - B / 200.0;
        double x = Xn * FInv(fx), y = Yn * FInv(fy), z = Zn * FInv(fz);
        x /= 100.0; y /= 100.0; z /= 100.0;
        double r = x * 3.2406 + y * -1.5372 + z * -0.4986;
        double g = x * -0.9689 + y * 1.8758 + z * 0.0415;
        double b = x * 0.0557 + y * -0.2040 + z * 1.0570;
        return new Rgb24(ToByte(FromLinear(r)), ToByte(FromLinear(g)), ToByte(FromLinear(b)));
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static double FromLinear(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;
    private static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : (7.787 * t + 16.0 / 116.0);
    private static double FInv(double t)
    {
        double t3 = t * t * t;
        return t3 > 0.008856 ? t3 : (t - 16.0 / 116.0) / 7.787;
    }
    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test src/Photobooth.Tests --filter LabColorTests`
Expected: PASS (6 cases).

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/LabColor.cs src/Photobooth.Tests/Backgrounds/LabColorTests.cs
git commit -m "feat(harmonization): add CIELAB color conversion helper"
```

---

## Task 4: Extract `Compose` with Enabled=false parity (TDD)

This task refactors the blend loop into a pure method and proves the disabled path is identical to the legacy blend. Existing `CompositingServiceTests` callers are updated to the new signature.

**Files:**
- Modify: `src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs`
- Modify: `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs`
- Modify: `src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs`

- [ ] **Step 1: Update existing tests to the new signature (failing)**

In `CompositingServiceTests.cs`, change both `await svc.ApplyAsync(baseFile, "blue.jpg");` calls to:

```csharp
await svc.ApplyAsync(baseFile, "blue.jpg", new HarmonizationSettings { Enabled = false });
```

Add `using Photobooth.Shared;` at the top if not present. These assertions (red stays red, blue stays blue) define the disabled-path parity contract.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter CompositingServiceTests`
Expected: FAIL — `ApplyAsync` has no 3-arg overload (compile error).

- [ ] **Step 3: Update the interface**

Replace `ICompositingService.cs` contents:

```csharp
using Photobooth.Shared;

namespace Photobooth.Web.Features.Backgrounds;

public interface ICompositingService
{
    Task ApplyAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, CancellationToken ct = default);
    Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default);
    Task RemoveAsync(string baseFileName, CancellationToken ct = default);
}
```

> `PreviewAsync` is implemented in Task 6; add a throwing stub now so the project compiles (see Step 4).

- [ ] **Step 4: Refactor `CompositingService` to use `Compose`**

In `CompositingService.cs`:

Add usings at top:

```csharp
using Photobooth.Shared;
using SixLabors.ImageSharp.Processing.Processors.Convolution;
```

Change `ApplyAsync` signature to:

```csharp
    public async Task ApplyAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, CancellationToken ct = default)
```

Replace the manual blend block (the `using var composite = new Image<Rgb24>(w, h);` loop, lines ~60-73) with:

```csharp
        using var composite = Compose(original, matte, backdrop, settings);
```

After the `RemoveAsync` method, add the pure compose method and a temporary preview stub:

```csharp
    /// <summary>
    /// Size-agnostic composite: optional Reinhard color match on the foreground, alpha blend,
    /// optional light wrap. With <see cref="HarmonizationSettings.Enabled"/> false this is a
    /// plain alpha blend identical to the legacy path.
    /// </summary>
    internal static Image<Rgb24> Compose(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, HarmonizationSettings h)
    {
        int w = fg.Width, hgt = fg.Height;

        // Foreground buffer we may color-correct in place.
        var corrected = fg.Clone();
        try
        {
            if (h.Enabled && h.ColorMatch && h.ColorMatchStrength > 0)
                ApplyColorMatch(corrected, matte, bg, h.ColorMatchStrength);

            var composite = new Image<Rgb24>(w, hgt);
            for (int y = 0; y < hgt; y++)
                for (int x = 0; x < w; x++)
                {
                    float a = matte[x, y].PackedValue / 255f;
                    var f = corrected[x, y];
                    var b = bg[x, y];
                    composite[x, y] = new Rgb24(
                        (byte)(f.R * a + b.R * (1 - a)),
                        (byte)(f.G * a + b.G * (1 - a)),
                        (byte)(f.B * a + b.B * (1 - a)));
                }

            if (h.Enabled && h.LightWrap && h.LightWrapStrength > 0)
                ApplyLightWrap(composite, matte, bg, h.LightWrapStrength);

            return composite;
        }
        finally { corrected.Dispose(); }
    }

    // Implemented in Task 5.
    private static void ApplyColorMatch(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, double strength) { }
    // Implemented in Task 5.
    private static void ApplyLightWrap(Image<Rgb24> composite, Image<L8> matte, Image<Rgb24> bg, double strength) { }

    public Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default)
        => throw new NotImplementedException();
```

> The two private effect methods are empty stubs here so Task 4 proves only the parity/refactor. They are filled in Task 5. Empty bodies mean color match / light wrap are no-ops until then — acceptable because the parity test runs with `Enabled = false`.

- [ ] **Step 5: Run to verify parity passes**

Run: `dotnet test src/Photobooth.Tests --filter CompositingServiceTests`
Expected: PASS (both existing tests — disabled path unchanged from legacy blend).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/ICompositingService.cs src/Photobooth.Web/Features/Backgrounds/CompositingService.cs src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs
git commit -m "refactor(harmonization): extract pure Compose with disabled-path parity"
```

---

## Task 5: Implement color match + light wrap (TDD)

**Files:**
- Modify: `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs`
- Modify: `src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs`

- [ ] **Step 1: Write failing effect tests**

Add to `CompositingServiceTests.cs` (these call `CompositingService.Compose` directly with in-memory images, no disk):

```csharp
    private static (Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg) MakeScene(Rgb24 fgColor, Rgb24 bgColor)
    {
        var fg = new Image<Rgb24>(Size, Size, fgColor);
        var bg = new Image<Rgb24>(Size, Size, bgColor);
        var matte = new Image<L8>(Size, Size);
        // Left half opaque subject, right half background.
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                matte[x, y] = new L8((byte)(x < Size / 2 ? 255 : 0));
        return (fg, matte, bg);
    }

    [Fact]
    public void Compose_ColorMatch_ShiftsSubjectTowardBackdrop()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var matched = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, ColorMatch = true, ColorMatchStrength = 1.0, LightWrap = false });
            // Sample interior subject pixel (left), away from edges.
            var p0 = plain[4, 16];
            var p1 = matched[4, 16];
            // Subject pulled toward blue backdrop: blue up, red down.
            Assert.True(p1.B > p0.B, $"blue {p1.B} should exceed {p0.B}");
            Assert.True(p1.R < p0.R, $"red {p1.R} should drop below {p0.R}");
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }

    [Fact]
    public void Compose_ColorMatch_ZeroStrength_EqualsPlainBlend()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var zero = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, ColorMatch = true, ColorMatchStrength = 0.0, LightWrap = false });
            Assert.Equal(plain[4, 16], zero[4, 16]);
            Assert.Equal(plain[27, 16], zero[27, 16]);
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }

    [Fact]
    public void Compose_LightWrap_TouchesEdgeBandOnly()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var wrapped = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, LightWrap = true, LightWrapStrength = 1.0, ColorMatch = false });
            // Fully-opaque interior (far left) unchanged.
            Assert.Equal(plain[2, 16], wrapped[2, 16]);
            // Fully-transparent exterior (far right) unchanged.
            Assert.Equal(plain[30, 16], wrapped[30, 16]);
            // Edge band (around x = Size/2) changed.
            bool edgeChanged = false;
            for (int x = Size / 2 - 2; x <= Size / 2 + 1; x++)
                if (!plain[x, 16].Equals(wrapped[x, 16])) edgeChanged = true;
            Assert.True(edgeChanged, "expected light wrap to alter the edge band");
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test src/Photobooth.Tests --filter CompositingServiceTests`
Expected: FAIL — `Compose_ColorMatch_ShiftsSubjectTowardBackdrop` and `Compose_LightWrap_TouchesEdgeBandOnly` fail (effects are no-op stubs); the zero-strength and parity tests pass.

- [ ] **Step 3: Implement `ApplyColorMatch`**

Replace the empty `ApplyColorMatch` stub in `CompositingService.cs` with:

```csharp
    private static void ApplyColorMatch(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, double strength)
    {
        int w = fg.Width, h = fg.Height;

        // Foreground stats over subject pixels (alpha > 0.5), background stats over all pixels.
        var fgStat = new RunningStat();
        var bgStat = new RunningStat();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (bl, ba, bb) = LabColor.RgbToLab(bg[x, y]);
                bgStat.Add(bl, ba, bb);
                if (matte[x, y].PackedValue > 127)
                {
                    var (fl, fa, fb) = LabColor.RgbToLab(fg[x, y]);
                    fgStat.Add(fl, fa, fb);
                }
            }

        if (fgStat.Count == 0 || bgStat.Count == 0) return;

        var (fMeanL, fMeanA, fMeanB) = fgStat.Mean();
        var (fStdL, fStdA, fStdB) = fgStat.Std();
        var (bMeanL, bMeanA, bMeanB) = bgStat.Mean();
        var (bStdL, bStdA, bStdB) = bgStat.Std();

        double sL = fStdL > 1e-4 ? bStdL / fStdL : 1.0;
        double sA = fStdA > 1e-4 ? bStdA / fStdA : 1.0;
        double sB = fStdB > 1e-4 ? bStdB / fStdB : 1.0;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (matte[x, y].PackedValue == 0) continue; // skip pure background pixels
                var (l, a, b) = LabColor.RgbToLab(fg[x, y]);
                double tL = (l - fMeanL) * sL + bMeanL;
                double tA = (a - fMeanA) * sA + bMeanA;
                double tB = (b - fMeanB) * sB + bMeanB;
                // Lerp toward the transferred color by strength.
                double oL = l + (tL - l) * strength;
                double oA = a + (tA - a) * strength;
                double oB = b + (tB - b) * strength;
                fg[x, y] = LabColor.LabToRgb(oL, oA, oB);
            }
    }

    private struct RunningStat
    {
        private double _sumL, _sumA, _sumB, _sqL, _sqA, _sqB;
        public int Count { get; private set; }

        public void Add(double l, double a, double b)
        {
            _sumL += l; _sumA += a; _sumB += b;
            _sqL += l * l; _sqA += a * a; _sqB += b * b;
            Count++;
        }
        public (double, double, double) Mean() => (_sumL / Count, _sumA / Count, _sumB / Count);
        public (double, double, double) Std()
        {
            double n = Count;
            double vL = Math.Max(0, _sqL / n - (_sumL / n) * (_sumL / n));
            double vA = Math.Max(0, _sqA / n - (_sumA / n) * (_sumA / n));
            double vB = Math.Max(0, _sqB / n - (_sumB / n) * (_sumB / n));
            return (Math.Sqrt(vL), Math.Sqrt(vA), Math.Sqrt(vB));
        }
    }
```

- [ ] **Step 4: Implement `ApplyLightWrap`**

Replace the empty `ApplyLightWrap` stub with:

```csharp
    private static void ApplyLightWrap(Image<Rgb24> composite, Image<L8> matte, Image<Rgb24> bg, double strength)
    {
        int w = composite.Width, h = composite.Height;

        // Blurred copy of the backdrop provides the wrap color.
        using var blurred = bg.Clone();
        float radius = Math.Max(2f, Math.Min(w, h) / 100f);
        blurred.Mutate(c => c.GaussianBlur(radius));

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float a = matte[x, y].PackedValue / 255f;
                if (a <= 0.05f || a >= 0.95f) continue; // edge band only
                // Peak at mid-band; 4*a*(1-a) peaks at a=0.5.
                float f = (float)(4.0 * a * (1.0 - a) * strength);
                var c = composite[x, y];
                var bWrap = blurred[x, y];
                composite[x, y] = new Rgb24(
                    (byte)Math.Min(255, c.R + bWrap.R * f),
                    (byte)Math.Min(255, c.G + bWrap.G * f),
                    (byte)Math.Min(255, c.B + bWrap.B * f));
            }
    }
```

> Requires `using SixLabors.ImageSharp.Processing;` (already present in the file).

- [ ] **Step 5: Run to verify all pass**

Run: `dotnet test src/Photobooth.Tests --filter CompositingServiceTests`
Expected: PASS (all 5 cases).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/CompositingService.cs src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs
git commit -m "feat(harmonization): implement Reinhard color match and light wrap"
```

---

## Task 6: Implement `PreviewAsync` (TDD)

**Files:**
- Modify: `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs`
- Modify: `src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs`

- [ ] **Step 1: Write failing test**

Add to `CompositingServiceTests.cs` (reuses the disk-based setup pattern from `ApplyAsync_Composites_Foreground_Over_Backdrop`; factor the option/service wiring inline):

```csharp
    [Fact]
    public async Task PreviewAsync_Returns_Downscaled_Jpeg()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb_prev_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images"); var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display"); var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data"); var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(200, 200, new Rgb24(255, 0, 0))) orig.SaveAsJpeg(Path.Combine(images, baseFile));
            using (var bg = new Image<Rgb24>(200, 200, new Rgb24(0, 0, 255))) bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg"));
            var photo = Options.Create(new PhotoboothOptions { ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display, MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds });
            var imageService = new ImageService(photo, new MatteQueue(), NullLogger<ImageService>.Instance);
            var svc = new CompositingService(new StubMatteService(mattes), new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance), new BackgroundSelectionStore(photo), imageService, photo, NullLogger<CompositingService>.Instance);

            var bytes = await svc.PreviewAsync(baseFile, "blue.jpg", new HarmonizationSettings { Enabled = false }, maxWidth: 100);

            Assert.NotEmpty(bytes);
            using var preview = Image.Load<Rgb24>(bytes);
            Assert.True(preview.Width <= 100, $"width {preview.Width}");
            // No file written for preview.
            Assert.False(File.Exists(Path.Combine(images, ImageVariants.CompositeFileName(baseFile))));
        }
        finally { Directory.Delete(root, true); }
    }
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter PreviewAsync_Returns_Downscaled_Jpeg`
Expected: FAIL — `NotImplementedException`.

- [ ] **Step 3: Implement `PreviewAsync`**

Replace the throwing `PreviewAsync` stub in `CompositingService.cs` with:

```csharp
    /// <summary>
    /// Renders a downscaled composite for live preview. No disk writes, no thumbnail/display regen.
    /// Color stats are computed at the reduced size, so the preview is an approximation of the
    /// full-resolution Apply result.
    /// </summary>
    public async Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default)
    {
        var backdropPath = _catalog.ResolveFullPath(backgroundId)
            ?? throw new FileNotFoundException($"Background not found: {backgroundId}");
        var mattePath = await _matte.EnsureMatteAsync(baseFileName, ct);
        var originalPath = Path.Combine(_options.ImagesDirectory, baseFileName);

        using var original = await Image.LoadAsync<Rgb24>(originalPath, ct);
        int fullW = original.Width, fullH = original.Height;
        int w = Math.Min(maxWidth, fullW);
        int h = (int)Math.Round((double)fullH / fullW * w);
        if (w < 1 || h < 1) { w = fullW; h = fullH; }

        if (original.Width != w) original.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var matte = await Image.LoadAsync<L8>(mattePath, ct);
        matte.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var backdrop = await Image.LoadAsync<Rgb24>(backdropPath, ct);
        backdrop.Mutate(c => c.Resize(new ResizeOptions
        {
            Size = new Size(w, h),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));

        using var composite = Compose(original, matte, backdrop, settings);
        using var ms = new MemoryStream();
        await composite.SaveAsJpegAsync(ms, ct);
        return ms.ToArray();
    }
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test src/Photobooth.Tests --filter CompositingServiceTests`
Expected: PASS (all cases including preview).

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/CompositingService.cs src/Photobooth.Tests/Backgrounds/CompositingServiceTests.cs
git commit -m "feat(harmonization): add low-res preview rendering"
```

---

## Task 7: Persist settings in the selection store (TDD)

**Files:**
- Modify: `src/Photobooth.Web/Features/Backgrounds/IBackgroundSelectionStore.cs`
- Modify: `src/Photobooth.Web/Features/Backgrounds/BackgroundSelectionStore.cs`
- Modify: `src/Photobooth.Web/Features/Backgrounds/CompositingService.cs` (persist in `ApplyAsync`)
- Test: `src/Photobooth.Tests/Backgrounds/BackgroundSelectionStoreTests.cs` (create)

- [ ] **Step 1: Write failing store test**

Create `src/Photobooth.Tests/Backgrounds/BackgroundSelectionStoreTests.cs`:

```csharp
using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
using Xunit;

namespace Photobooth.Tests.Backgrounds;

public class BackgroundSelectionStoreTests
{
    private static BackgroundSelectionStore NewStore(out string dataDir)
    {
        dataDir = Path.Combine(Path.GetTempPath(), "pb_store_" + Guid.NewGuid().ToString("N"));
        return new BackgroundSelectionStore(Options.Create(new PhotoboothOptions { DataDirectory = dataDir }));
    }

    [Fact]
    public void Save_And_ReadSettings_RoundTrips()
    {
        var store = NewStore(out var dir);
        try
        {
            var settings = new HarmonizationSettings { Enabled = true, LightWrap = false, LightWrapStrength = 0.3, ColorMatch = true, ColorMatchStrength = 0.8 };
            store.Save("img.jpg", "bg1", settings);

            Assert.Equal("bg1", store.Read("img.jpg"));
            var read = store.ReadSettings("img.jpg");
            Assert.NotNull(read);
            Assert.False(read!.LightWrap);
            Assert.Equal(0.8, read.ColorMatchStrength);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadSettings_LegacySidecar_ReturnsNull_NoThrow()
    {
        var store = NewStore(out var dir);
        try
        {
            var sidecarDir = Path.Combine(dir, "backgrounds");
            Directory.CreateDirectory(sidecarDir);
            File.WriteAllText(Path.Combine(sidecarDir, "img.json"), "{\"BackgroundId\":\"bg1\"}");

            Assert.Equal("bg1", store.Read("img.jpg"));
            Assert.Null(store.ReadSettings("img.jpg"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test src/Photobooth.Tests --filter BackgroundSelectionStoreTests`
Expected: FAIL — `Save` 3-arg overload and `ReadSettings` don't exist (compile error).

- [ ] **Step 3: Update the interface**

Replace `IBackgroundSelectionStore.cs`:

```csharp
using Photobooth.Shared;

namespace Photobooth.Web.Features.Backgrounds;

public interface IBackgroundSelectionStore
{
    void Save(string baseFileName, string backgroundId, HarmonizationSettings? harmonization = null);
    string? Read(string baseFileName);
    HarmonizationSettings? ReadSettings(string baseFileName);
    void Delete(string baseFileName);
}
```

- [ ] **Step 4: Update the store implementation**

In `BackgroundSelectionStore.cs`, add `using Photobooth.Shared;`, then replace the `Selection` record, `Save`, and `Read`, and add `ReadSettings`:

```csharp
    private sealed record Selection(string BackgroundId, HarmonizationSettings? Harmonization = null);

    public void Save(string baseFileName, string backgroundId, HarmonizationSettings? harmonization = null)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathFor(baseFileName), JsonSerializer.Serialize(new Selection(backgroundId, harmonization)));
    }

    public string? Read(string baseFileName) => ReadSelection(baseFileName)?.BackgroundId;

    public HarmonizationSettings? ReadSettings(string baseFileName) => ReadSelection(baseFileName)?.Harmonization;

    private Selection? ReadSelection(string baseFileName)
    {
        var p = PathFor(baseFileName);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<Selection>(File.ReadAllText(p)); }
        catch { return null; }
    }
```

- [ ] **Step 5: Persist settings from `ApplyAsync`**

In `CompositingService.ApplyAsync`, change `_store.Save(baseFileName, backgroundId);` to:

```csharp
        _store.Save(baseFileName, backgroundId, settings);
```

- [ ] **Step 6: Run to verify it passes**

Run: `dotnet test src/Photobooth.Tests --filter BackgroundSelectionStoreTests`
Expected: PASS (both cases).

- [ ] **Step 7: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/IBackgroundSelectionStore.cs src/Photobooth.Web/Features/Backgrounds/BackgroundSelectionStore.cs src/Photobooth.Web/Features/Backgrounds/CompositingService.cs src/Photobooth.Tests/Backgrounds/BackgroundSelectionStoreTests.cs
git commit -m "feat(harmonization): persist per-image settings in selection sidecar"
```

---

## Task 8: Endpoints — pass settings + preview route + populate ImageInfo

**Files:**
- Modify: `src/Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs`
- Modify: `src/Photobooth.Web/Api/PhotoboothController.cs:136-145` (gallery builder)

- [ ] **Step 1: Resolve settings + add preview endpoint**

In `BackgroundEndpoints.cs`:

Add usings if missing: `using Photobooth.Shared;`.

Change the apply handler body (the `MapPost(".../background", ...)`) to resolve defaults and pass settings:

```csharp
        app.MapPost("/api/images/{fileName}/background",
            async (string fileName, ApplyBackgroundRequest req, ICompositingService compositing,
                   IOptions<PhotoboothOptions> opts, IBackgroundSelectionStore store) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName || ImageVariants.IsComposite(fileName)) return Results.BadRequest("Invalid filename");
            var settings = req.Harmonization ?? opts.Value.Harmonization.ToSettings();
            await compositing.ApplyAsync(fileName, req.BackgroundId, settings);
            return Results.Ok(BuildInfo(fileName, opts.Value, store));
        }).AllowAnonymous();
```

Add the preview endpoint right after it:

```csharp
        app.MapPost("/api/images/{fileName}/background/preview",
            async (string fileName, ApplyBackgroundRequest req, ICompositingService compositing,
                   IOptions<PhotoboothOptions> opts) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName || ImageVariants.IsComposite(fileName)) return Results.BadRequest("Invalid filename");
            var settings = req.Harmonization ?? opts.Value.Harmonization.ToSettings();
            var bytes = await compositing.PreviewAsync(fileName, req.BackgroundId, settings, maxWidth: 720);
            return Results.File(bytes, "image/jpeg");
        }).AllowAnonymous();
```

- [ ] **Step 2: Populate `Harmonization` in `BuildInfo`**

In `BackgroundEndpoints.cs`, in the `BuildInfo` helper, add to the returned `ImageInfo` initializer (after `AppliedBackgroundId`):

```csharp
            Harmonization = hasBg ? store.ReadSettings(baseFile) : null,
```

- [ ] **Step 3: Populate `Harmonization` in the gallery builder**

In `PhotoboothController.cs` `GetGallery`, add to the `new ImageInfo` initializer (after `AppliedBackgroundId`):

```csharp
                Harmonization = hasBg ? _selectionStore.ReadSettings(img.FileName) : null
```

(Add a comma after the preceding `AppliedBackgroundId` line.)

- [ ] **Step 4: Build**

Run: `dotnet build src/Photobooth.Web`
Expected: Build succeeded, 0 errors.

- [ ] **Step 5: Run full test suite to confirm nothing else broke**

Run: `dotnet test src/Photobooth.Tests`
Expected: PASS (all tests).

- [ ] **Step 6: Commit**

```bash
git add src/Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs src/Photobooth.Web/Api/PhotoboothController.cs
git commit -m "feat(harmonization): pass settings to apply, add preview endpoint, expose per-image settings"
```

---

## Task 9: Client API methods

**Files:**
- Modify: `src/Photobooth.Client/Services/PhotoboothApiClient.cs:127-145`

- [ ] **Step 1: Update apply + add preview**

In `PhotoboothApiClient.cs`, replace `ApplyBackgroundAsync` with the settings-aware version and add `PreviewBackgroundAsync`:

```csharp
    public async Task<ImageInfo?> ApplyBackgroundAsync(string fileName, string backgroundId, HarmonizationSettings settings)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync(
                $"api/images/{Uri.EscapeDataString(fileName)}/background",
                new ApplyBackgroundRequest { BackgroundId = backgroundId, Harmonization = settings });
            return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<ImageInfo>() : null;
        }
        catch { return null; }
    }

    /// <summary>Returns a data URL for the preview image, or null on failure.</summary>
    public async Task<string?> PreviewBackgroundAsync(string fileName, string backgroundId, HarmonizationSettings settings)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync(
                $"api/images/{Uri.EscapeDataString(fileName)}/background/preview",
                new ApplyBackgroundRequest { BackgroundId = backgroundId, Harmonization = settings });
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            return $"data:image/jpeg;base64,{Convert.ToBase64String(bytes)}";
        }
        catch { return null; }
    }
```

> `Convert` is in `System`; ensure `using System;` is present (it is implicit in modern SDK projects). `HarmonizationSettings` comes from `Photobooth.Shared` — confirm the file's existing `using Photobooth.Shared;`.

- [ ] **Step 2: Build client**

Run: `dotnet build src/Photobooth.Client`
Expected: Build succeeded, 0 errors. (Existing `ApplyBackgroundAsync` callers in `BackgroundPicker.razor` now break — fixed in Task 10. If the client build fails only on `BackgroundPicker.razor` arg count, that is expected and resolved next task.)

- [ ] **Step 3: Commit**

```bash
git add src/Photobooth.Client/Services/PhotoboothApiClient.cs
git commit -m "feat(harmonization): client apply-with-settings and preview calls"
```

---

## Task 10: Picker UI — controls + live preview

**Files:**
- Modify: `src/Photobooth.Client/Components/BackgroundPicker.razor`
- Modify: localization resource (locate via `grep -rn "background.original" src/Photobooth.Client`)

- [ ] **Step 1: Add localization keys**

Add these keys (both `de` and `en`) alongside existing `background.*` keys:

- `background.harmonize` → de: "Anpassung", en: "Harmonization"
- `background.lightwrap` → de: "Lichtsaum", en: "Light wrap"
- `background.colormatch` → de: "Farbabgleich", en: "Color match"
- `background.apply` → de: "Übernehmen", en: "Apply"

- [ ] **Step 2: Rewrite `BackgroundPicker.razor`**

Replace the file with (preserves tile grid + original-remove; adds selection state, controls, debounced preview, Apply):

```razor
@inject PhotoboothApiClient Api
@implements IDisposable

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
                <div class="bg-tile @(_pendingId is null ? "selected" : "")" @onclick="SelectOriginal">
                    <MudIcon Icon="@Icons.Material.Filled.HideImage" Size="Size.Large" />
                    <span>@L["background.original"]</span>
                </div>
                @foreach (var bg in _backgrounds)
                {
                    var id = bg.Id;
                    <div class="bg-tile @(_pendingId == id ? "selected" : "")" @onclick="() => SelectBackground(id)">
                        <img src="@bg.ThumbnailUrl" alt="@bg.Name" loading="lazy" />
                    </div>
                }
            </div>

            @if (_pendingId is not null)
            {
                <div class="bg-preview">
                    @if (_previewSrc is not null)
                    {
                        <img src="@_previewSrc" alt="preview" />
                    }
                    @if (_previewing)
                    {
                        <MudProgressLinear Color="Color.Primary" Indeterminate="true" Class="mt-1" />
                    }
                </div>

                <div class="bg-harmonize mt-2">
                    <MudSwitch T="bool" @bind-Value="_h.Enabled" @bind-Value:after="OnSettingsChanged"
                               Label="@L["background.harmonize"]" Color="Color.Primary" />

                    <MudSwitch T="bool" @bind-Value="_h.LightWrap" @bind-Value:after="OnSettingsChanged"
                               Label="@L["background.lightwrap"]" Color="Color.Primary" Disabled="@(!_h.Enabled)" />
                    <MudSlider T="double" Min="0" Max="100" Step="1"
                               Value="_h.LightWrapStrength * 100"
                               ValueChanged="v => OnStrengthChanged(isWrap: true, v)"
                               Disabled="@(!_h.Enabled || !_h.LightWrap)" />

                    <MudSwitch T="bool" @bind-Value="_h.ColorMatch" @bind-Value:after="OnSettingsChanged"
                               Label="@L["background.colormatch"]" Color="Color.Primary" Disabled="@(!_h.Enabled)" />
                    <MudSlider T="double" Min="0" Max="100" Step="1"
                               Value="_h.ColorMatchStrength * 100"
                               ValueChanged="v => OnStrengthChanged(isWrap: false, v)"
                               Disabled="@(!_h.Enabled || !_h.ColorMatch)" />
                </div>
            }
        }
    </DialogContent>
    <DialogActions>
        @if (!_busy && _pendingId is not null)
        {
            <MudButton Color="Color.Primary" Variant="Variant.Filled" OnClick="Apply">@L["background.apply"]</MudButton>
        }
        <MudButton OnClick="Cancel">@L["common.close"]</MudButton>
    </DialogActions>
</MudDialog>

@code {
    [CascadingParameter] private IMudDialogInstance MudDialog { get; set; } = default!;
    [Parameter] public string FileName { get; set; } = "";
    [Parameter] public string? SelectedId { get; set; }
    [Parameter] public HarmonizationSettings? InitialSettings { get; set; }
    [Parameter] public HarmonizationSettings? Defaults { get; set; }

    private List<BackgroundInfo> _backgrounds = new();
    private bool _busy;
    private bool _previewing;
    private string? _pendingId;
    private string? _previewSrc;
    private HarmonizationSettings _h = new();
    private CancellationTokenSource? _debounceCts;

    protected override async Task OnInitializedAsync()
    {
        _backgrounds = (await Api.GetBackgroundsAsync()).ToList();
        _h = InitialSettings ?? Defaults ?? new HarmonizationSettings();
        _pendingId = SelectedId;
        if (_pendingId is not null) await RequestPreview();
    }

    private async Task SelectBackground(string id)
    {
        _pendingId = id;
        await RequestPreview();
    }

    private void SelectOriginal()
    {
        _pendingId = null;
        _previewSrc = null;
        _debounceCts?.Cancel();
    }

    private async Task OnSettingsChanged() => await RequestPreview();

    private async Task OnStrengthChanged(bool isWrap, double percent)
    {
        var v = Math.Clamp(percent / 100.0, 0, 1);
        _h = isWrap ? _h with { LightWrapStrength = v } : _h with { ColorMatchStrength = v };
        await RequestPreview();
    }

    private async Task RequestPreview()
    {
        if (_pendingId is null) return;
        _debounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        try
        {
            await Task.Delay(350, cts.Token);
            _previewing = true; StateHasChanged();
            var src = await Api.PreviewBackgroundAsync(FileName, _pendingId, _h);
            if (!cts.Token.IsCancellationRequested && src is not null)
                _previewSrc = src;
        }
        catch (TaskCanceledException) { /* superseded by a newer request */ }
        finally
        {
            if (_debounceCts == cts) { _previewing = false; StateHasChanged(); }
        }
    }

    private async Task Apply()
    {
        if (_pendingId is null) { await ApplyOriginal(); return; }
        _busy = true; StateHasChanged();
        var info = await Api.ApplyBackgroundAsync(FileName, _pendingId, _h);
        MudDialog.Close(DialogResult.Ok(info));
    }

    private async Task ApplyOriginal()
    {
        _busy = true; StateHasChanged();
        var info = await Api.RemoveBackgroundAsync(FileName);
        MudDialog.Close(DialogResult.Ok(info));
    }

    private void Cancel() => MudDialog.Cancel();

    public void Dispose() => _debounceCts?.Cancel();
}
```

- [ ] **Step 3: Pass defaults/initial settings from the caller**

Find where `BackgroundPicker` is opened as a dialog:

Run: `grep -rn "BackgroundPicker" src/Photobooth.Client --include=*.razor --include=*.cs`

At each open site, supply `Defaults` from the already-fetched `ClientConfig.HarmonizationDefaults` (the client loads config via `Api.GetConfigAsync()` — reuse the cached config the caller holds) and `InitialSettings` from the image's `ImageInfo.Harmonization` (now populated by Task 8 — non-null when a background is already applied). The component prefers `InitialSettings`, then `Defaults`, then compiled defaults. Add the `DialogParameters` entry, e.g.:

```csharp
var parameters = new DialogParameters<BackgroundPicker>
{
    { x => x.FileName, fileName },
    { x => x.SelectedId, image.AppliedBackgroundId },
    { x => x.InitialSettings, image.Harmonization },
    { x => x.Defaults, config.HarmonizationDefaults },
};
```

> The exact local variable names depend on the open site (it holds an `ImageInfo` for the image being edited). Use that record's `AppliedBackgroundId` and `Harmonization`.

> If the open site does not already hold a `ClientConfig`, pass `Defaults = null`; the component falls back to `new HarmonizationSettings()` whose defaults match the server's compiled defaults. Note this in a code comment at the call site.

- [ ] **Step 4: Build client**

Run: `dotnet build src/Photobooth.Client`
Expected: Build succeeded, 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/Photobooth.Client/Components/BackgroundPicker.razor
# also add the modified caller file(s) and localization resource reported by the greps
git commit -m "feat(harmonization): picker controls with live preview"
```

---

## Task 11: Full verification

- [ ] **Step 1: Full build**

Run: `dotnet build`
Expected: Build succeeded, **0 warnings, 0 errors** (zero-warning policy).

- [ ] **Step 2: Full test suite**

Run: `dotnet test`
Expected: PASS — all tests green.

- [ ] **Step 3: Manual smoke (operator)**

Run the app (`dotnet run --project src/Photobooth.Web`), capture/select an image, open the background picker:
- Pick a backdrop → preview appears within ~1s.
- Toggle master off → preview reverts to plain cutout look; sliders disable.
- Drag Color Match → subject tint shifts toward backdrop; preview updates after drag settles.
- Drag Light Wrap → edge glow appears.
- Apply → full-res composite saved; reopen gallery shows the composite.

- [ ] **Step 4: Final commit (if any doc/cleanup)**

```bash
git add -A
git commit -m "chore(harmonization): verification pass"
```

---

## Self-Review Notes

- **Spec coverage:** settings model (T1), defaults+appsettings+ClientConfig (T2), LAB (T3), Compose+parity (T4), color match+light wrap (T5), preview (T6), persistence (T7), endpoints (T8), client API (T9), picker UI (T10), verification (T11). All spec sections mapped.
- **Signature consistency:** `ApplyAsync(string, string, HarmonizationSettings, CancellationToken)`, `PreviewAsync(string, string, HarmonizationSettings, int, CancellationToken)`, `Compose(Image<Rgb24>, Image<L8>, Image<Rgb24>, HarmonizationSettings)`, `Save(string, string, HarmonizationSettings?)`, `ReadSettings(string)` — used identically across tasks.
- **Known approximation:** preview color stats at reduced resolution differ slightly from full-res (documented in `PreviewAsync` summary and spec Tradeoffs).
- **Per-image restore:** `ImageInfo.Harmonization` (T1) is populated by `BuildInfo` and the gallery builder (T8) from the persisted sidecar (T7); the picker seeds `InitialSettings` from it (T10), falling back to operator defaults then compiled defaults. Legacy sidecars (no settings) → null → defaults.
```
