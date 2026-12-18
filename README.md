# FluentInk

**Offline-first handwriting whiteboard, infinite canvas, and PDF annotation studio for Windows 10/11.**

Built natively with **.NET 10**, **WPF**, **Windows Ink**, **Direct2D/Direct3D11**, **PDFsharp**, and optional offline **VietOCR (ONNX)** — designed for teachers, lecturers, engineers, and students. Zero mandatory accounts, zero ads, and no subscription.

[![Get it from Microsoft Store](https://img.shields.io/badge/Microsoft%20Store-FluentInk%20(Free)-14B8A6?style=for-the-badge&logo=windows)](https://apps.microsoft.com/detail/9N5DSXXFBNPN)
![Version](https://img.shields.io/badge/Version-4.1.0-0F766E?style=for-the-badge)
![Architecture](https://img.shields.io/badge/Arch-x64%20%7C%20ARM64-334155?style=for-the-badge)
![Languages](https://img.shields.io/badge/Languages-6%20(EN%20%7C%20VI%20%7C%20JA%20%7C%20KO%20%7C%20ZH%20%7C%20ES)-1E293B?style=for-the-badge)

![FluentInk V4.1 ChalkGreen Two-Sidebar Workspace](packaging/StoreAssets/Screenshots/en-US/01_chalkboard_two_sidebars.png)

---

## Key Features (V4.1)

### Free Forever
- **Low-Latency Windows Ink:** Pen, Fountain Pen, Pencil, Highlighter Marker, whole-stroke & segment Erasers, and Lasso move/resize/recolor.
- **Eye-Friendly Default Chalkboard:** Opens on a crisp **ChalkGreen Grid** canvas with 7 adaptive high-contrast chalk colors and clean `2.5 DIP` default pens (also supports Cream, White, and 10 paper templates including Ruled, Grid, Dots, School Grid, Handwriting Practice, Grading Book, and Music Staff).
- **Symmetric Two-Sidebar Workspace:** Minimal floating toolbar on top, collapsible Right Tools & Teaching Rail (`46px ↔ 236px`), Left File & Settings Drawer with inline Recent Files, Focus Mode (`Tab`), and up to **5 concurrent notebook tabs**.
- **Precision Geometry & STEM:** Virtual Ruler (rotate with scroll/drag), **34 built-in vector templates** (2D axes, triangles, 3D solids, unit circle, sine wave, Venn), Smart Shape Snap, Zoom Writing Box, Eyedropper, and Insert/Collapse Vertical Space.
- **PDF Studio & Ink Search:** Annotate PDFs (up to 14 pages in Free), search handwritten ink and PDF text across 6 languages, extract offline Vietnamese/English handwriting (**VietOCR**), insert images/Camera/Markdown, and render **offline LaTeX math equations**.
- **One-Click Sample Lesson Board:** Jump straight into a curated chalkboard lesson with vector shapes and LaTeX equations from the Left File Drawer or Settings.
- **Security & Export Studio:** AES-GCM password/PIN encryption for `.fink` files, automatic crash recovery checkpoints, Export Studio (`1×–3×` PNG, PDF, Print), and 6-language UI (**English, Vietnamese, Japanese, Korean, Simplified Chinese, Spanish**).
- **Native Dual Architecture:** Dedicated `win-x64` and native `win-arm64` packages for Surface Pro 11 / Snapdragon Copilot+ PCs.

### FluentInk Premium (`fluentink-premium` · One-Time Purchase)
- Fullscreen **Presentation Mode (`F5`)** with Laser Pointer, Spotlight, and 3-second fading ink
- Annotate PDFs of **15+ pages**, insert blank pages, rotate, and reorder PDF pages
- True **OLED Black Paper** & **Virtual Protractor / Compass (`P`)**
- **AI Teaching Assistant (BYOK)** — Bring Your Own Key multi-provider streaming & math insertion
- Unlimited **Audio Sync Recording** linked to ink strokes (`> 5 min`)
- 10–20 Version History snapshots plus Library Folders & Tags
- Export 16:9 Presentation Frames directly to PDF

---

## Tóm tắt nhanh (Tiếng Việt)

**FluentInk** là ứng dụng bảng viết tay vô tận và chú thích PDF chạy **offline-first** cho Windows 10/11, tối ưu cho giáo viên dạy học online, sinh viên và kỹ sư:
- Mở sẵn **Bảng xanh rêu (ChalkGreen) kẻ ô vuông** dịu mắt cùng 7 màu phấn tự thích ứng.
- Giao diện **2 Sidebar đối xứng**, đa tab (tối đa 5 phiên), 34 mẫu hình STEM, Thước/Compa ảo, chèn **LaTeX offline**, nhận dạng chữ viết tay tiếng Việt (**VietOCR**), ghi âm đồng bộ nét bút **Audio Sync** và **Trợ giảng AI (BYOK)**.
- Hỗ trợ gốc cả **`x64`** và **`ARM64`**, 6 ngôn ngữ, không quảng cáo, không bắt buộc tài khoản.
- Tải miễn phí tại [Microsoft Store](https://apps.microsoft.com/detail/9N5DSXXFBNPN).

---

## Build & Verify

Requirements: Windows 10/11, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), Windows SDK (for `makeappx.exe` when building MSIX).

```powershell
# Build Release solution
dotnet build FluentInk.sln -c Release

# Run verification suites
dotnet run --project tools/Verify/Verify.csproj -c Release
dotnet run --project tools/VerifyStore/VerifyStore.csproj -c Release
dotnet run --project tools/VerifyRecovery/VerifyRecovery.csproj -c Release -- --v4
dotnet run --project tools/VerifyRecovery/VerifyRecovery.csproj -c Release

# Build unsigned Store MSIX packages (x64 & arm64)
.\tools\Build-Msix.ps1 -Store -Version 4.1.0.0 -Architecture x64
.\tools\Build-Msix.ps1 -Store -Version 4.1.0.0 -Architecture arm64
```

---

## Documentation

- [Architecture Overview](docs/ARCHITECTURE.md)
- [Privacy Policy (EN / VI)](docs/PRIVACY_POLICY.md)
- [Store Release & Testing Notes](docs/STORE_RELEASE.md)
- [Store Submission Guide (V4 / V4.1)](docs/STORE_SUBMISSION_V4.md)
- [Performance Notes](docs/PERFORMANCE.md)

---

## License & Publisher

Published by **MTD Studio** · Microsoft Store ID: `9N5DSXXFBNPN` · Package Identity: `MTDStudio.FluentInk`.
