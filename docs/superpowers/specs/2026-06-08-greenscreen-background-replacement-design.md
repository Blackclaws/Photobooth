# Greenscreen / Background Replacement — Design

**Date:** 2026-06-08
**Status:** Approved (design); pending implementation plan
**Feature:** Replace the real-world background behind photobooth subjects with a guest-chosen backdrop, using local ML person-matting (no literal green screen, no solid-colour backdrop required).

---

## 1. Goal & Scope

Let guests put themselves in front of a backdrop of their choosing **after** a photo is captured.

- **Post-capture only** for v1. The raw/original capture file is **never modified** (non-destructive).
- **Fully offline / local** — all matting runs in-process on the booth via ONNX Runtime. No cloud, no internet dependency at run time.
- Guest chooses the backdrop **after capture**, on the **result screen** and in the **gallery lightbox** (re-composite on demand).
- The composited photo is what **prints** and **shares** (QR) when a backdrop is applied; otherwise the original is used.
- Target hardware: **CPU-only mini PC / NUC** (no GPU).
- Quality is prioritised over speed (matte computed eagerly in the background), but model tier is **configurable down** for low-powered deployments.

### Explicitly out of scope (v1)
- **Live-preview matting** (compositing the live MJPEG feed in real time). Verified infeasible on CPU-only hardware — even the light model is ~0.5–1.5 s/*frame*; real-time needs a GPU/NPU. This is a future **hardware-tier** feature, decoupled from this post-capture pipeline.
- Multi-person depth ordering, manual matte touch-up, AI-generated backdrops.

### Conventions honoured
- Follow the **existing API style** (`ApiController` + minimal-API endpoints). Do **not** introduce Wolverine or Marten — this project doesn't use them; the **filesystem is the source of truth** (no DB).
- Reuse `SixLabors.ImageSharp` (already referenced) for all decode/resize/normalise/composite work.

---

## 2. Model Selection (researched + adversarially verified)

Two configurable tiers, both **license-clean for offline personal/non-commercial use** (and commercial-safe), both with **ready-to-run ONNX weights — no export step**.

### High tier (default): BiRefNet-lite (Swin-Tiny backbone)
- **License:** MIT (code + weights).
- **ONNX:** `https://huggingface.co/onnx-community/BiRefNet_lite-ONNX` → `onnx/model.onnx` (~224 MB, **FP32**).
- **Inference size:** 1024×1024, NCHW.
- **Normalisation:** ImageNet — mean `[0.485, 0.456, 0.406]`, std `[0.229, 0.224, 0.225]`, **RGB** order.
- **Output:** single-channel matte in `[0,1]` (matting export is already activated; apply sigmoid only if a logits export is used).
- **Why:** best hair/edge quality among candidates that survived all verification lenses; MIT-clean; bilateral-reference architecture handles arbitrary real-world backgrounds well.

### Light tier: MODNet (photographic portrait matting, MobileNetV2 backbone)
- **License:** Apache-2.0 (code + weights).
- **ONNX:** `https://huggingface.co/DavG25/modnet-pretrained-models` → `models/modnet_photographic_portrait_matting.onnx` (~26 MB). Fallback: official export script `github.com/ZHKKKe/MODNet/blob/master/onnx/export_onnx.py`.
- **Inference size:** 512×512, NCHW.
- **Normalisation:** subtract `127.5` / divide `127.5`. **Channel-order trap:** the community ONNX export expects **BGR** (the PyTorch checkpoint is RGB). Validate on a known test image during provisioning and flip if the matte is garbage/inverted.
- **Output:** `(1,1,512,512)` matte in `[0,1]`.
- **Why:** small, fast, robust on weak hardware; the right low-power tier. Hair slightly behind BiRefNet-lite but recovered by the shared guided-filter step.

### Verified latency (plan around these, not the optimistic survey numbers)
| Tier | Inference res | Full pipeline / photo (quad-core NUC) | Weak box (N100 / 2-core) |
|------|--------------|----------------------------------------|--------------------------|
| High (BiRefNet-lite) | 1024² on a **downscaled** copy | ~3–8 s | ~10–20 s |
| Light (MODNet) | 512² | ~0.5–1.5 s | ~1.5–3 s |

Inference runs on a **downscaled** copy (never native 16 MP); the matte is upscaled back and refined. **Benchmark on the real box before fixing the default tier.**

### Rejected (must stay rejected)
- **RMBG-2.0** — CC BY-NC (blocks any future commercial pivot) + refuted CPU latency (13–25 s @ 1024², minutes at 16 MP) + only "medium" hair.
- **RVM** — GPL-3.0 + refuted CPU latency + video-recurrent (not a still-image fit).
- **Full BiRefNet (SwinL, ~973 MB)** — too slow on CPU.
- **FP16 / INT8 quantization** — a CPU false-economy: often *slower* on non-VNNI NUC CPUs and degrades boundary-sensitive matte quality. Default **FP32**.

---

## 3. Architecture — Server (`Photobooth.Web`)

New units, each with one clear purpose:

### Configuration
- **`MattingOptions`** (bound from `Photobooth:Matting`, mirrors existing options pattern):
  - `bool Enabled = true`
  - `MattingTier Tier = High` (enum `{ Light, High }`)
  - `string ModelsDirectory = "./data/models"` (co-located with raws, **not** under `wwwroot`)
  - `int InferenceResolution` (tier default: 1024 High / 512 Light; overridable)
  - `bool RefineWithGuidedFilter = true`
  - `int MaxConcurrentMatteJobs = 1`
  - Per-tier descriptor record: `{ ModelFileName, DownloadUrl, Sha256, InputSize, Normalization, ChannelOrder }`.
- **`PhotoboothOptions`** additions: `bool EnableBackgrounds = true`, `string BackgroundsDirectory = "./data/backgrounds"`, `string MattesDirectory = "./data/matte"` (internal alpha-matte cache; created at startup alongside the other dirs in `Program.cs`).

### Matting
- **`IMatteModel`** — strategy interface, one implementation per tier. Isolates per-model differences: input size, normalisation, channel order (RGB/BGR), output activation. Pure transform of pixels↔tensor; **unit-testable with known tensors**.
- **`IMatteService`** — owns the **singleton `InferenceSession`** (thread-safe for `Run()`; weights paged in once). `EnsureMatteAsync(baseFileName)`:
  1. Load original (`Image<Rgb24>`, **read-only — never mutated**).
  2. Resize-with-pad to inference size (`ResizeMode.Pad`, bicubic; record scale/pad to undo).
  3. Build `float[]` NCHW, normalise per model.
  4. `session.Run()` → read single-channel output span; clamp `[0,1]`.
  5. Unpad → upscale alpha matte to full resolution (bicubic).
  6. **Guided-filter refine** against the full-res original RGB (edge-preserving; recovers hair on busy backgrounds). *Single biggest quality lever — essential, not optional.*
  7. Cache the result as an **8-bit L8 grayscale alpha matte** PNG at `MattesDirectory/{baseFileName}.png` (small; the original JPEG remains the RGB source for compositing).
- **Matte job queue** — a hosted-service consumer over a `System.Threading.Channels.Channel<string>`, concurrency capped at `MaxConcurrentMatteJobs` (default 1, protects 2-core / 8 GB boxes). The capture path **enqueues** the base filename; matting is **fire-and-forget** so capture UX is never blocked.
- **Guided-filter helper** — implemented in-process with ImageSharp primitives (box filter), ~100 LOC. No OpenCV / no native deps.

### Compositing & backgrounds
- **`ICompositingService`**:
  - `ApplyAsync(baseFileName, backgroundId)`: load original RGB + cached alpha matte + chosen backdrop; backdrop **aspect-filled (cover)** to the capture canvas; `out = original.rgb * α + backdrop.rgb * (1 − α)` (ImageSharp `DrawImage` SrcOver / premultiplied). Write sibling **`ImagesDirectory/{base}__bg.jpg`** + regenerate its thumb/display. Write selection sidecar.
  - `RemoveAsync(baseFileName)`: delete the composite sibling + its derived + the sidecar → reverts to original.
- **`IBackgroundCatalog`** — enumerate operator backdrops from `BackgroundsDirectory` (id = filename), serve full + generated thumbnails. A built-in **"Original / none"** option is always offered by the client (no backdrop = original).

### Variant model (filesystem-as-truth, no DB)
- Active composite for a capture = **`{base}__bg.jpg`** (at most one; re-styling overwrites it; picking "Original" deletes it).
- Alpha-matte cache = `MattesDirectory/{base}.png`.
- Selection record = sidecar `DataDirectory/backgrounds/{base}.json` = `{ backgroundId }` (drives picker highlight; minor — existence of the composite already encodes "has background").
- **Repo change:** `FileSystemImageRepository.GetAllFileNamesAsync` filters `*__bg.jpg` out of the gallery listing (variants, not separate photos).
- **Effective-file resolver** (shared helper): `EffectiveFile(base) = "{base}__bg.jpg"` if it exists, else `"{base}.jpg"`. Used by gallery URLs, **print**, and **QR/share** — so the existing `lp` print command and Nextcloud-by-filename sharing work **unchanged** on the composite (composite lands in the synced `ImagesDirectory`, so it shares + prints with zero changes to `PrintService` / `QrCodeService`).

---

## 4. Data Flow

1. **Capture** → `ImageService.ProcessCapturedImageAsync` (unchanged: move original, gen thumb/display) → **enqueue matte job** (base filename).
2. **Matte worker** → `IMatteService.EnsureMatteAsync` → caches the alpha matte. No backdrop baked in.
3. **Guest taps "Background"** (result screen or lightbox) → `BackgroundPicker` shows backdrop grid + "Original" tile.
   - Pick a backdrop → `POST /api/images/{base}/background {backgroundId}` → composite written → effective URLs returned → preview updates. If the matte isn't ready yet → brief spinner (poll status / `EnsureMatteAsync` awaits).
   - Pick "Original" → `DELETE /api/images/{base}/background` → revert.
4. **Print / QR** resolve the effective file → the composite when applied.

---

## 5. API (new)

| Method | Route | Body | Returns |
|--------|-------|------|---------|
| GET | `/api/backgrounds` | — | `[{ id, name, thumbnailUrl }]` |
| GET | `/api/backgrounds/{id}` (+ `/thumb`) | — | backdrop image |
| POST | `/api/images/{fileName}/background` | `{ backgroundId }` | updated `ImageInfo` (effective URLs, status) |
| DELETE | `/api/images/{fileName}/background` | — | updated `ImageInfo` (reverted) |
| GET | `/api/images/{fileName}/matte/status` | — | `ready \| processing \| failed` |

All filename / `backgroundId` inputs sanitised (`Path.GetFileName`, reject path traversal) as existing endpoints do.

---

## 6. Client (`Photobooth.Client`)

- **`BackgroundPicker`** — MudBlazor component: thumbnail grid of backdrops + an "Original" tile; spinner while compositing; highlights the current selection.
- **`ResultScreen`** + **`ImageLightbox`** — add a **Background** button that opens the picker; update the displayed image on apply/revert.
- **`PhotoboothApiClient`** — add `GetBackgroundsAsync`, `ApplyBackgroundAsync`, `RemoveBackgroundAsync`, `GetMatteStatusAsync`.
- **`ImageInfo`** (Shared) += `bool HasBackground`, `string? AppliedBackgroundId`.
- **`ClientConfig`** (Shared) += `bool EnableBackgrounds`; surfaced from `GET /api/config` (gated by `MattingOptions.Enabled` AND model availability).

---

## 7. Model Provisioning

- Model `.onnx` files are large binaries — **not committed to git**. Add `./data/models` to `.gitignore`.
- **Download-on-first-run** with integrity check: on startup (or an admin/setup action), if `MattingOptions.Enabled` and the configured tier's model is absent from `ModelsDirectory`, fetch from its pinned Hugging Face URL over HTTP, **verify SHA-256**, then load. The SHA-256 is recorded (pinned in the tier descriptor) from the file actually downloaded during implementation/provisioning — verified, not guessed.
- **Air-gapped path:** a one-time staging step — copy the `.onnx` files onto the box via USB into `./data/models`, or run a `fetch-models` admin action on a connected machine. Document both pinned URLs + SHA-256 hashes in README / ONBOARDING.
- **Disk budget:** ~250 MB if both tiers staged; ~26 MB if only Light.
- **Graceful degradation:** missing model + no network → matting **disabled** (log a warning, `EnableBackgrounds=false` to the client so the picker is hidden). Never crash startup.

---

## 8. Error Handling, Delete, Resource Use

- **Matte failure** → logged; photo remains fully usable without a background; picker surfaces "couldn't process this photo".
- **`ImageService.DeleteImageAsync`** also removes the regenerable artifacts (hard delete): matte cache PNG, composite sibling `{base}__bg.jpg`, composite's thumb/display, selection sidecar. The original + RAW continue to **soft-delete** (move to `_deleted_`) as today.
- **Memory:** a 16 MP RGB tensor + weights + ImageSharp buffers ≈ 500–700 MB transient. Fine on 16 GB, tight on 8 GB → `MaxConcurrentMatteJobs=1`; dispose `OrtValue` / `RunOptions` / `Image` promptly.
- **Quality realities:** downscaling 4928×3264 → 1024²/512² loses fine hair before the model sees it — the guided-filter refine against the full-res original is what recovers it. Arbitrary non-green, textured backgrounds are the hardest matting case; expect occasional halos/spill and the odd retake. A subtly uniform backdrop wall, if the venue allows, markedly improves results.

---

## 9. Testing (TDD) & Observability

- **New `Photobooth.Tests` project (xUnit)** — none exists today; added as part of this feature.
- **Unit tests:**
  - `IMatteModel` preprocessing — NCHW layout, normalisation values, RGB/BGR channel order (known small input → expected tensor).
  - Guided-filter helper — known input → expected smoothed/edge-preserved output.
  - Alpha compositing — `out = fg·α + bg·(1−α)` pixel-exact for representative α values; backdrop aspect-fill geometry.
  - Effective-file resolver — composite present/absent.
  - Repo variant filtering — `*__bg.jpg` excluded from gallery listing.
  - Delete cleanup — all derived artifacts + sidecar removed; original soft-deleted.
- **Service tests** use a **fake `IMatteModel`** returning a deterministic matte (no real model file needed in CI).
- **Real-model inference** test behind a skippable trait (requires a staged model file) — for local verification, not CI.
- **Logging** (structured): tier loaded, matte job start/end + duration ms, inference ms, composite ms, failures (with filename + tier).

---

## 10. New Dependency

- **`Microsoft.ML.OnnxRuntime`** (CPU-only, ≥ 1.16.0). **Do not** add `Microsoft.ML.OnnxRuntime.Gpu` (no GPU; pulls CUDA deps). Necessary for offline in-process matting — no lighter alternative.
- `SixLabors.ImageSharp` — already referenced; reused, no new image dependency.
- Guided filter — in-process, no NuGet.
