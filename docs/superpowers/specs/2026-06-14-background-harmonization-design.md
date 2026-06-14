# Background Harmonization (Lighting/Color Match) — Design

**Date:** 2026-06-14
**Status:** Approved (pending spec review)
**Builds on:** `2026-06-08-greenscreen-background-replacement-design.md`

## Problem

Greenscreen matting + compositing works, but the cut-out subject reads as pasted-on:
its color cast and edges don't match the chosen backdrop. We want to harmonize the
foreground to the background at composite time, with operator-tunable defaults and
per-image controls in the background picker.

True relighting (changing light direction on the subject) is out of scope — it needs
surface normals / an ML relight model. We instead apply two cheap, high-impact effects:

- **Color match (Reinhard color transfer)** — shift the subject's color statistics
  toward the backdrop's, so palette/temperature agree.
- **Light wrap** — bleed blurred backdrop color around the subject's edge band to kill
  the "sticker" edge.

## Goals

- Two independent effects, each with On/Off + 0–100% strength, under a master On/Off.
- Operator-configurable defaults via `appsettings.json` (`PhotoboothOptions`).
- Per-image override in the picker with a **live low-res preview** while dragging sliders.
- Full-resolution render only on explicit Apply.
- Settings persisted per capture so reopening the picker restores them.
- No new runtime dependencies (pure ImageSharp).

## Non-Goals

- True relighting / light-direction estimation.
- A runtime settings-editor UI (defaults live in `appsettings.json`).
- Changing the matting pipeline or model.

## Architecture

### Shared settings model — `Photobooth.Shared/ApiModels.cs`

```csharp
/// <summary>Foreground/background harmonization controls for compositing.</summary>
public sealed record HarmonizationSettings
{
    public bool Enabled { get; init; } = true;          // master switch
    public bool LightWrap { get; init; } = true;
    public double LightWrapStrength { get; init; } = 0.5;   // 0..1
    public bool ColorMatch { get; init; } = true;
    public double ColorMatchStrength { get; init; } = 0.5;  // 0..1
}
```

`ApplyBackgroundRequest` gains an optional field; null means "use server defaults":

```csharp
public sealed record ApplyBackgroundRequest
{
    public required string BackgroundId { get; init; }
    public HarmonizationSettings? Harmonization { get; init; }
}
```

`ClientConfig` exposes the defaults so the picker can seed its controls:

```csharp
public HarmonizationSettings HarmonizationDefaults { get; init; } = new();
```

### Configuration — `Photobooth.Web/Configuration/PhotoboothOptions.cs`

Nested options block bound from `appsettings.json`:

```csharp
public HarmonizationOptions Harmonization { get; set; } = new();

public sealed class HarmonizationOptions
{
    public bool Enabled { get; set; } = true;
    public bool LightWrap { get; set; } = true;
    public double LightWrapStrength { get; set; } = 0.5;
    public bool ColorMatch { get; set; } = true;
    public double ColorMatchStrength { get; set; } = 0.5;
}
```

`appsettings.json` documents the block under the existing `Photobooth` section.
`PhotoboothController.GetConfig` maps these into `ClientConfig.HarmonizationDefaults`.
Strengths are clamped to `[0,1]` on read (defensive — operator-edited file).

### Compositing core — `Photobooth.Web/Features/Backgrounds/CompositingService.cs`

Extract the blend into a pure, size-agnostic method shared by full-res apply and
low-res preview:

```csharp
internal static Image<Rgb24> Compose(
    Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, HarmonizationSettings h)
```

Pipeline inside `Compose`:

1. **Color match** (if `h.Enabled && h.ColorMatch && h.ColorMatchStrength > 0`):
   - Convert to LAB via new `LabColor` helper.
   - Foreground stats (mean + stddev per L/a/b channel) over pixels where
     `matte alpha > 0.5` (subject only).
   - Background stats over the full resized backdrop.
   - For each fg pixel: `out = (v - fgMean) * (bgStd / fgStd) + bgMean` per channel,
     guarding `fgStd == 0`. Lerp result toward the original by `ColorMatchStrength`.
   - Produces a color-corrected foreground buffer (LAB→RGB back).
2. **Alpha blend** (always): `composite = fgCorrected * a + bg * (1 - a)`.
3. **Light wrap** (if `h.Enabled && h.LightWrap && h.LightWrapStrength > 0`):
   - Gaussian-blur a copy of the resized backdrop; radius `≈ max(2, minDim / 100)`.
   - Edge factor: `f = saturate(window(a))` nonzero only for `0.05 < a < 0.95`,
     peaking mid-band (e.g. `f = 4*a*(1-a)` clamped, gated to the band).
   - Add `blurredBg * f * LightWrapStrength` onto the composite (screen/additive,
     clamped to 255).

When `h.Enabled` is false, `Compose` reduces to the current plain alpha blend — exact
regression parity.

`ApplyAsync` signature gains the settings (defaults resolved from options when the
request omits them):

```csharp
public async Task ApplyAsync(string baseFileName, string backgroundId,
                             HarmonizationSettings settings, CancellationToken ct = default)
```

New preview method (no disk writes, no thumbnail/display regen):

```csharp
public async Task<byte[]> PreviewAsync(string baseFileName, string backgroundId,
                                       HarmonizationSettings settings, int maxWidth,
                                       CancellationToken ct = default)
```

`PreviewAsync` loads original/matte/backdrop, downscales each to `maxWidth` (~720px,
preserving aspect), runs `Compose`, encodes JPEG to a byte array.

### Color helper — `Photobooth.Web/Features/Backgrounds/LabColor.cs`

Pure static RGB↔LAB conversion (sRGB → linear → XYZ → CIELAB, D65). ~40 lines.
Used only by color match. Unit-tested for round-trip accuracy.

### Endpoints — `Photobooth.Web/Features/Backgrounds/BackgroundEndpoints.cs`

- `POST /api/images/{fileName}/background` — body now carries optional
  `Harmonization`; resolve null → options defaults; pass to `ApplyAsync`.
- `POST /api/images/{fileName}/background/preview` — body
  `{ backgroundId, harmonization }`; same filename sanitization as apply; returns
  `image/jpeg` bytes from `PreviewAsync` (maxWidth fixed server-side, ~720).
  `AllowAnonymous`, consistent with existing background endpoints.

### Persistence — `BackgroundSelectionStore.cs`

Extend the sidecar record; missing field deserializes to null → treated as defaults
(backward compatible with existing `{ "BackgroundId": "..." }` files):

```csharp
private sealed record Selection(string BackgroundId, HarmonizationSettings? Harmonization);
```

`Save(baseFileName, backgroundId, settings)`, `ReadSettings(baseFileName)` added;
existing `Read` (returns id) retained for `BuildInfo`. `ApplyAsync` persists the
settings it used.

### Client API — `PhotoboothApiClient.cs`

- `ApplyBackgroundAsync(fileName, backgroundId, HarmonizationSettings settings)`.
- `PreviewBackgroundAsync(fileName, backgroundId, settings)` → returns a usable image
  source (object URL / data URL or response stream) for the `<img>`.

### Picker UI — `BackgroundPicker.razor`

After a tile is chosen, show the harmonization panel:

- Master `MudSwitch` (Enabled).
- `MudSwitch` + `MudSlider` (0–100) for Light Wrap.
- `MudSwitch` + `MudSlider` (0–100) for Color Match.
- Each slider disabled when its switch is off or master is off.
- A preview pane (`<img>`) above/beside the controls.
- **Apply** button (full-res) + **Close**.

Behavior:
- Sliders/switches seed from `ClientConfig.HarmonizationDefaults`, or from persisted
  per-image settings if reopening an image that already has a background.
- Any control change debounces ~350ms then calls `PreviewBackgroundAsync` and swaps
  the preview image; a small spinner/overlay indicates preview-in-flight.
- Apply calls `ApplyBackgroundAsync` with current settings, closes dialog with the
  resulting `ImageInfo` (unchanged downstream contract).
- Original tile → `RemoveBackgroundAsync` (unchanged).

`ImageInfo` / `BuildInfo` are unchanged; gallery rendering is unaffected.

## Data Flow

```
Pick tile / drag slider
  → (debounced) POST .../background/preview  → PreviewAsync → downscale → Compose → JPEG bytes → <img>
Apply
  → POST .../background {id, harmonization}   → ApplyAsync → Compose (full res) → JPEG + thumb/display
                                              → store.Save(id, settings)
Reopen picker
  → store.ReadSettings → seed controls
```

## Error Handling

- Strength values clamped `[0,1]` server-side (options read + request bind) and
  `0–100 → 0..1` mapped client-side.
- Preview endpoint failures return non-2xx; client keeps last good preview and shows a
  subtle error, never blocks Apply.
- `fgStd == 0` (flat subject region) guarded → skip color scale for that channel.
- Filename sanitization reused verbatim from apply (`Path.GetFileName`, composite-name
  rejection).
- Missing matte → `EnsureMatteAsync` already handles; preview surfaces the same status.

## Testing — `Photobooth.Tests/Backgrounds/`

`CompositingServiceTests` (extend) + new `LabColorTests`:

1. LAB round-trip: RGB→LAB→RGB within tolerance across sample colors.
2. `Compose` with `Enabled=false` is byte-identical to the legacy plain blend (regression guard).
3. `ColorMatchStrength=0` ≡ plain blend; `>0` shifts subject mean toward backdrop mean.
4. Light wrap touches only the edge band; fully-opaque interior and fully-transparent
   exterior pixels unchanged.
5. Preview output dimensions ≤ maxWidth; same settings yield proportional result to full-res.
6. Request with null `Harmonization` → options defaults applied by `ApplyAsync`.
7. Store round-trip: save settings, read back; legacy id-only sidecar deserializes to
   null settings without throwing.

## Tradeoffs

- **Preview is approximate.** Color stats computed at ~720px differ slightly from
  full-res, so the final render may shift a hair vs. preview. Accepted — full-res live
  preview is too slow per slider settle. Documented in code comment near `PreviewAsync`.
- **Color match over the whole backdrop**, not the region behind the subject. Simpler
  and stable; revisit only if results look off for strongly non-uniform backdrops.
- **Light wrap is additive**, not physically accurate. Cheap and sells the edge; that's
  the goal.

## Backward Compatibility

- Existing single-field background sidecars deserialize fine (new field → null → defaults).
- `ApplyBackgroundRequest.Harmonization` optional; old clients omitting it get defaults.
- `ImageInfo` and gallery contracts unchanged.
- No new dependencies.
