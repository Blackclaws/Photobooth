# Greenscreen (Background Replacement) — Operator Setup

Post-capture background replacement runs **fully offline** on the booth using a local
ONNX person-matting model. The original capture is never modified; the composite is a
sibling file that prints and shares like any other photo.

## Models (offline ML matting)

Model weights are **not committed to git** (they live under `./data/`, which is gitignored).
On first run with internet, the app downloads the configured tier's model into
`./data/models` and verifies its SHA-256 (when a hash is pinned in `MattingOptions`).

| Tier | File | URL | License |
|------|------|-----|---------|
| High (default) | `birefnet_lite.onnx` | https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/main/onnx/model.onnx | MIT |
| Light | `modnet_portrait.onnx` | https://huggingface.co/DavG25/modnet-pretrained-models/resolve/main/models/modnet_photographic_portrait_matting.onnx | Apache-2.0 |

**Air-gapped booth:** stage the file manually — download on a connected machine and copy the
`.onnx` into `./data/models/` via USB. If the configured model is missing and there is no
network, the feature **disables itself** (the Background button is hidden); the app still runs.

> **Pin the SHA-256 before production.** The hashes in `MattingOptions.High.Sha256` /
> `.Light.Sha256` ship empty (integrity check skipped). On a networked machine run
> `sha256sum <downloaded.onnx>` and paste the lowercase hash into `MattingOptions.cs`.

## Choosing a tier

`appsettings.json` → `Photobooth.Matting.Tier`:
- `High` — BiRefNet-lite, best hair/edge quality, ~3–8 s/photo on a quad-core NUC.
- `Light` — MODNet, ~0.5–1.5 s/photo, for low-powered boxes.

Other knobs under `Photobooth.Matting`: `Enabled`, `ModelsDirectory`, `RefineWithGuidedFilter`,
`InferenceResolutionOverride`, `GuidedFilterRadius`, `GuidedFilterEpsilon`.

The matte is computed once, eagerly, right after capture and cached under `./data/matte`, so
switching backdrops afterwards is near-instant.

## Backdrops

Drop backdrop images (`.jpg`/`.jpeg`/`.png`/`.webp`) into `./data/backgrounds`. They appear in
the picker automatically. Guests choose **Original** to revert to the unedited photo.

## What guests see

After capture, on the result screen (and in the gallery lightbox) a **Background** button opens
a picker. Selecting a backdrop composites the subject onto it; printing and the QR share then use
the composite. Picking **Original** removes the composite.

## Not supported (yet)

Live-preview matting (compositing the live camera feed in real time) is **not** feasible on a
CPU-only box and is intentionally out of scope. It would require GPU/NPU hardware.
