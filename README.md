# BoneAnim2D

A standalone **2D Skeletal (Bone) & Pixel Art Animation Studio** built with **C# and .NET 10 (WPF)** — zero external NuGet dependencies.

## Features

### Rigging & Deformation
- **Bone Hierarchy & Forward Kinematics (FK):** Add root/child bones, reparent, rename, delete, and **Duplicate Bone with Hierarchy (`Ctrl+D`)** (cloning child bones, attached sprites, and keyframes).
- **2-Bone Inverse Kinematics (IK):** Create 2-bone IK chains with draggable viewport target handles, bend-direction flip, and keyframeable IK targets.
- **2D Mesh Deformation & Skin Weights:** Bend sprites smoothly along multiple bones using 2D Linear Blend Skinning (LBS), **Volume-Preserving Squash & Foreshortening**, adjustable capsule **Weight Area Radius**, live weight heatmap overlay, and an interactive **Weight Paint Brush**.
- **Direct Sprite & Pivot Gizmo:** Drag sprite offsets and pivot crosshairs directly in the viewport.

### Sprite & Texture Tools
- **Packed Texture / Atlas Slicer:** Import packed sprite sheets, select pieces with click-and-drag rectangles, **Auto-Trim Transparent Borders**, and attach directly to bones.
- **Pixel Art Viewport Toggle:** Switch between smooth (`HighQuality`) and crisp pixel-art (`NearestNeighbor`) texture filtering.
- **Sprite Visibility / Swap Keyframing:** Keyframe sprite visibility per frame for blinking eyes, hand gestures, or weapon swaps.

### Timeline & Animation Workflow
- **Frame-Based Timeline:** Duration in frames, configurable FPS, **Rescale Animation**, **Playback Speed (`0.1x–4.0x`)**, and **Loop Section (In/Out range)**.
- **Multi-Select Keyframes:** Marquee box select, `Ctrl+Click` toggle, group drag-move, **Copy (`Ctrl+C`) / Paste (`Ctrl+V`)**, Delete, and per-keyframe easing (`Linear`, `EaseInOut`, `EaseIn`, `EaseOut`, `Step`).
- **Pose Tools & Overlays:** **Onion Skinning** (red/green previous & next ghost frames), **Full Pose Copy/Paste**, **Mirror Pose (`L ↔ R`)**, **Ground Line**, **Reference Image Overlay**, and full **Undo / Redo (`Ctrl+Z` / `Ctrl+Y`)**.

### Exporting & Pixel Art Pipeline
- **Spritesheet PNG + JSON Atlas Metadata:** Configurable frame size, export FPS, Horizontal/Vertical/Grid layouts, padding, Auto-Fit centering, and game-engine-ready `.json` frame atlases.
- **Pixel Art Exporter Module:** Crisp downscale quantization (`1×–16×`), alpha threshold cutoff, built-in retro palettes (`Sweetie 16`, `PICO-8`, `Endesga 32`, `GameBoy 4`, `NES 16`, `Grayscale 8`), adaptive Median-Cut palette extraction, custom `.hex`/`.gpl`/`.png` palette loading, **Bayer 4×4 Ordered Dithering**, and crisp 4-way/8-way/auto-tinted pixel outlines.
- **Animated GIF, PNG Frame Sequence & Batch Export All Clips.**

## Quick Start

### Run from Release
Download the latest `BoneAnim2D-v1.0.0-win-x64.zip` from [Releases](../../releases), extract, and run `BoneAnim2D.exe` (requires [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)).

### Build from Source
```powershell
dotnet run
```

### Publish Standalone Release
```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

## Shortcuts

| Action | Shortcut / Input |
| :--- | :--- |
| **Move / Rotate Bone** | Drag bone joint / drag tip or body |
| **Resize Bone Length (Setup Mode)** | `Shift` + Drag tip |
| **Pan / Zoom Viewport** | Right or Middle-drag / Mouse Wheel |
| **Play / Pause** | `Space` |
| **Set Keyframe** | `K` |
| **Copy / Paste Keyframes** | `Ctrl+C` / `Ctrl+V` |
| **Duplicate Bone (+ Hierarchy)** | `Ctrl+D` |
| **Undo / Redo** | `Ctrl+Z` / `Ctrl+Y` |
| **Save / Open Project** | `Ctrl+S` / `Ctrl+O` |
