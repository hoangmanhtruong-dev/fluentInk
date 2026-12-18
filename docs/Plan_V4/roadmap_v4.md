# FluentInk V4 — Master Plan: Phân tích Toàn diện PDF Lộ trình, Sửa 5 Màn hình Thực tế & Chia 4 Phase Triển khai

> **Nguồn đầu vào hợp nhất:**
> 1. Tài liệu 14 trang [Scrible Ink và lộ trình tính năng cho FluentInk.pdf](file:///d:/project_for_mtd/microsoft_app/fluentInk/docs/Plan_V4/Scrible%20Ink%20v%C3%A0%20l%E1%BB%99%20tr%C3%ACnh%20t%C3%ADnh%20n%C4%83ng%20cho%20FluentInk.pdf).
> 2. 5 ảnh chụp màn hình thực tế & yêu cầu nâng cấp: `Version History`, `Export Hub`, `Quick Export`, `Pen Settings`, `FluentInk Settings` + hỗ trợ **>= 6 ngôn ngữ**.
> 3. Nền tảng **V4 Đợt 1** đã hoàn thành trong [plan.md](file:///d:/project_for_mtd/microsoft_app/fluentInk/docs/Plan_V4/plan.md) (Menu `File`, Session Switcher 5 phiên, sửa crash `Library`, mở đa định dạng + Kéo-thả, Bảo mật PIN).

---

## 1. Phân tích & Đối chiếu Toàn bộ 14 trang PDF với FluentInk Hiện tại

Tài liệu PDF đưa ra lộ trình biến **FluentInk** từ một bảng viết Windows gọn nhẹ thành công cụ vượt mặt **Scrble Ink** và cạnh tranh trực tiếp **Goodnotes Windows / Notability / Xournal++**, với định vị cốt lõi:
> *"App Windows gọn nhẹ, chạy offline, tìm được chữ viết tay tiếng Việt trên mọi hãng máy."*

| Nhóm tính năng (theo PDF) | Yêu cầu trong PDF (tr. 1–14) | Hiện trạng FluentInk V4.0 | Khoảng trống cần làm & Phase đích |
|---|---|---|---|
| **Viết & Vẽ (tr. 1–2)** | 2 ngón zoom/pan, chống tỳ tay; toggle viết ngón tay; chạm đúp zoom | Đã có 2 ngón zoom/pan & chống tỳ tay; thiếu toggle viết ngón tay & chạm đúp zoom | **Phase 1 & 4:** Bổ sung toggle viết ngón tay trong Tab `Bút & Giấy`, chạm đúp zoom |
| **Writing Pane (tr. 1, 4)** | Ô viết đáy màn hình tự cuộn sang phải khi chạm **80% bề rộng** & tự xuống dòng | Có `Workspace.WritingZoom.cs` (mở/đóng 2×–4×) nhưng phải bấm nút mũi tên thủ công | **Phase 4:** Nâng cấp Writing Zoom thêm chế độ **Auto-Advance 80% + tự xuống dòng** |
| **Bút, Màu & Eyedropper (tr. 2)** | 4 loại bút, highlighter, **7 màu nhanh**, bảng màu, **hút màu từ đối tượng khác**, kéo chuột phải tẩy 1 lần | Có 3 bút (`Pen`, `Fountain`, `Marker`), 5 màu nhanh, bảng màu, nút bên bút tẩy tạm | **Phase 1 & 4:** Lên **7 màu nhanh** + nút **Eyedropper** + bút `Pencil / Brush` + tùy chọn chuột phải tẩy |
| **Văn bản gõ (tr. 2)** | Chèn chữ, chỉnh font, cỡ, màu, **đậm / nghiêng / gạch chân** | Có `CanvasObjectKind.Text`, cỡ chữ & màu, thiếu Font/B/I/U | **Phase 4:** Bổ sung `Bold`, `Italic`, `Underline`, chọn font vào `CanvasObject` |
| **Hình học & Nắn hình (tr. 2, 5)** | **34 hình mẫu**, tự động nhận dạng hình + **Undo về nét gốc**, chỉ nhận đường thẳng, giữ bút nắn hình | Có 11 hình mẫu + giữ 0.45s nắn 4 hình cơ bản, Thước & Đo góc chuẩn | **Phase 4:** Mở rộng lên **34 hình mẫu** + chế độ nắn hình giữ Undo nét gốc |
| **Trang giấy & Giãn dòng (tr. 2–3)** | 5+ kiểu (có **Khuông nhạc**), **nạp ảnh/SVG làm mẫu riêng**, lưu note thành mẫu, chỉnh màu lề, **giãn khoảng trống dọc**, **tiêu đề tự động OCR** | Có 9 mẫu giấy + 4 màu bảng; chưa có Khuông nhạc, nạp mẫu riêng, giãn khoảng trống, auto-title | **Phase 4:** Thêm **Khuông nhạc**, công cụ **Space Insert/Collapse (kéo giãn dọc)**, **Custom Paper Template**, **Auto-Title OCR** |
| **Nhận dạng, Chia sẻ & Thư viện (tr. 3–6)** | Ink → chữ **thay thế nét tại chỗ**; **In ấn (Print)**; **Gallery có Thumbnail**; chọn thư mục lưu mặc định; **Tìm chữ viết tay nền** & **Tìm chữ trong PDF**; **Ghi âm đồng bộ nét vẽ (Audio Sync)** | Có OCR Copy/Markdown; chưa Print; Library dạng Card (chưa Thumbnail); tìm chữ viết tay thủ công; chưa có Audio Sync | **Phase 1 (Print, Default Folder)** + **Phase 4 (Thumbnail Gallery, Ink-to-Text Replace, Background OCR Index + PDF Text Search, Audio Sync)** |
| **Cài đặt 2 cột & API/Agent AI (tr. 7–11)** | **Cài đặt 2 cột menu trái 200px**; tab **API & Agent** (khóa ở Free, trả phí BYOK: Gemini/OpenAI/Claude/OpenRouter/Ollama); lưu key **Windows Credential Locker**; **Đếm token & hạn mức tháng 80%/100%**; **Kiểm soát riêng tư** (xem trước, che tên HS, cờ *"AI không được đọc"*); **Thanh chat bên phải `Ctrl+Shift+A`** (360px / `<1000px` slide-over, thẻ Xem trước Chèn-Sửa-Bỏ có Undo, chống prompt injection); **Tour 7 bước lấy API key** | Cài đặt hiện chỉ 1 cột ngắn; chưa có AI Chat / BYOK / Credential Locker / Privacy guard | **Phase 1 (Khung Settings 2 cột + tab API & Agent khóa giới thiệu ở Free)** → **Phase 3 (Toàn bộ BYOK AI, Thanh Chat, Agent 4 cấp quyền, Tour 7 bước)** |
| **Lớp học Online & Livestream (tr. 12–13)** | **Vẽ đè màn hình** (trong suốt, phím tắt chuyển vẽ ↔ click xuyên qua); **Cửa sổ trình chiếu sạch** (Zoom/OBS/TikTok Window Capture); **`WDA_EXCLUDEFROMCAPTURE`** + nút **`Đang phát`**; Hướng dẫn **Wacom/Huion/XP-Pen** | Có Presentation Mode F5 trên cùng 1 cửa sổ; chưa có Overlay xuyên màn hình, chưa có cửa sổ trình chiếu tách riêng, chưa có `WDA_EXCLUDEFROMCAPTURE` | **Phase 2:** Cửa sổ Vẽ đè màn hình (`Topmost` click-through), Cửa sổ Trình chiếu thứ 2, nút `Đang phát (On-Air)`, bảng kiểm tra/hướng dẫn driver Wacom/Surface |
| **Cloud & Pháp lý (tr. 13–14)** | **OneDrive** (`Files.ReadWrite.AppFolder`), **Google Drive** (`drive.file`); **Luật BVDLCN 91/2025** (Điều 9, 20, 24) & **Điều khoản Gemini** (≥ 18 tuổi, cảnh báo gói API miễn phí) | Chưa có đồng bộ Cloud; chưa có màn hình đồng thuận ≥ 18 tuổi / bảo vệ dữ liệu học sinh | **Phase 3 (Cảnh báo pháp lý & ≥ 18 tuổi trước khi dùng AI)** + **Phase 4 (OneDrive & Google Drive scoped sync)** |

---

## 2. Kiểm toán 5 Ảnh Chụp Thực tế & Thiết kế Nâng cấp UI/UX (Phase 1)

| Ảnh người dùng gửi | Lỗi / Điểm yếu quan trọng lộ ra | Giải pháp cụ thể trong Phase 1 |
|---|---|---|
| **Ảnh 1: `Version History...`** | - Tiêu đề còn dính dấu `...`.<br>- Khi chưa có bản ghi đè, hiện ô trống cụt ngủn.<br>- Không tạo được Snapshot thủ công có ghi chú; chưa hỗ trợ khôi phục đè thẳng vào sổ hiện tại. | - Sửa tiêu đề sạch (`"Lịch sử phiên bản"`).<br>- Thêm **Empty State** giải thích rõ cách Version History hoạt động + nút **`Tạo mốc lưu ngay`** (`Snapshot có nhãn`, vd `"Trước khi giảng lớp 10A"`).<br>- Hỗ trợ tùy chỉnh giới hạn lưu (**`5 / 10 / 20` mốc**) và thêm nút **`Khôi phục trực tiếp`** (tự động lưu snapshot bản hiện tại trước khi hoàn nguyên). |
| **Ảnh 2: `Export Hub`** | - Bố cục cơ bản đã gọn, nút Teal đẹp, nhưng thiếu **Xem trước hình ảnh thực tế**.<br>- Thiếu **JPG / WebP**, thiếu **Copy ảnh thẳng vào Clipboard**, thiếu chọn **Phạm vi trang PDF** (trang hiện tại / từ–đến) và **In ấn (Print)**. | - Nâng cấp thành **Export Studio 2 cột**: Trái = Chọn định dạng (`PNG`, `JPG`, `WebP`, `PDF`, `Tóm tắt PDF`, `Slide 16:9`) + Tùy chọn + Phạm vi trang; Phải = **Thumbnail Xem trước trực tiếp** + thông số px/MB + 3 nút: **`Xuất tệp…`**, **`Sao chép ảnh`**, **`In ngay`**. |
| **Ảnh 3: `Quick Export → Xuất ảnh PNG`** | - Vẫn mở dialog `ComboBox` cũ kỹ.<br>- **Cứng tiếng Việt (`"Xuất ảnh PNG"`, `"Vùng xuất"`, `"Nền"`, `"Trắng"`)** ngay cả khi app đang đặt **English**. | - **Xóa bỏ hẳn dialog ComboBox cũ.**<br>- Các nút trong `Xuất nhanh ▸` thực thi **1-click thật** (mở thẳng hộp thoại lưu file với thiết lập Export Studio gần nhất, hỗ trợ đủ 6 ngôn ngữ), hoặc giữ `Ctrl+E` để chỉnh chi tiết. |
| **Ảnh 4: `Pen Settings`** | - **Cứng 100% tiếng Việt** (`"Cài đặt bút"`, `"Nút bên..."`, `"Làm mượt nét"`) lẫn nút `"Save"`/`"Cancel"` tiếng Anh.<br>- `ToggleSwitch` & `Slider` bị **màu tím hệ thống Windows**.<br>- Bố cục 1 cột dàn trải, chưa có đường cong lực nhấn trực quan. | - Chuyển 100% sang bộ khóa `Loc` 6 ngôn ngữ.<br>- Override toàn bộ resource `SliderThumbBackground`, `SliderTrackValueFill`, `ToggleSwitchFillOn` thành **FluentInk Teal**.<br>- Nâng lên dạng thẻ nhóm hiện đại + **Đồ thị đường cong lực nhấn (Pressure Curve Preview)** trực tiếp + nút mở **Hướng dẫn bật Windows Ink cho Wacom / Huion / XP-Pen** + tùy chọn **Viết bằng ngón tay** & **Kéo chuột phải để tẩy**. |
| **Ảnh 5: `FluentInk Settings`** | - **Bug UI nặng:** 3 nút ở dưới **mất sạch chữ**, chỉ hiện 3 icon trần (`[bút]`, `[i]`, `[play]`) vì helper `Button(label, glyph, act)` ưu tiên hiện `FontIcon` và bỏ qua `label` khi truyền cả hai!<br>- Chỉ hỗ trợ 2 ngôn ngữ (`vi` / `en`). | - Sửa triệt để bug mất chữ trên các nút có cả icon + text (tạo helper `IconTextButton`).<br>- Nâng cấp lên **Cửa sổ Cài đặt 2 cột (Sidebar trái ~195px + Nội dung cuộn phải)** gồm **6 tab** chuẩn bản vẽ PDF tr. 10–11: `1. Chung & 6 Ngôn ngữ`, `2. Bút & Giấy`, `3. Lưu trữ & Phiên bản`, `4. Nhận dạng OCR`, `5. API & Agent AI`, `6. Trợ giúp & Giới thiệu`.<br>- Bổ sung **6 ngôn ngữ** (`vi`, `en`, `ja`, `ko`, `zh-CN`, `es`) + mở nhanh tab 2 khi bấm `Cài đặt bút…`. |

---

## 3. Lộ trình Tổng thể V4 (4 Phase)

```mermaid
flowchart TD
    P0["Phase 0 (Đã xong - V4.0)<br/>Menu File, Fix crash Library, 5 phiên sổ,<br/>Open đa định dạng + Drag & Drop, PIN Strength"]
    P1["Phase 1 (V4.1) — UI/UX Studio & 6 Ngôn ngữ<br/>Settings 2 cột 6 tab · Export Studio & Quick Export<br/>Version History Snapshot · Pen Settings Teal<br/>6 ngôn ngữ (vi/en/ja/ko/zh-CN/es)"]
    P2["Phase 2 (V4.2) — Dạy học Online & Livestream<br/>Vẽ đè màn hình Click-through · Cửa sổ trình chiếu sạch<br/>WDA_EXCLUDEFROMCAPTURE · Nút Đang phát (On-Air)<br/>Hỗ trợ Wacom/Huion/XP-Pen & Màn thứ 2"]
    P3["Phase 3 (V4.3) — Trợ giảng AI (API & Agent)<br/>BYOK Credential Locker · Đếm Token & Hạn mức 80/100%<br/>Kiểm soát riêng tư · Thanh Chat Ctrl+Shift+A<br/>Agent 4 cấp quyền + Tour 7 bước lấy key"]
    P4["Phase 4 (V4.4) — Vượt Scrble & Cloud<br/>Writing Pane tự cuộn 80% · 7 màu + Eyedropper<br/>34 hình mẫu + Undo nét gốc · Khuông nhạc & Giãn dòng<br/>Ghi âm đồng bộ nét · OneDrive & Google Drive"]

    P0 --> P1 --> P2 --> P3 --> P4
```

### Phân tầng Miễn phí (Free) vs Trả phí (Premium)

| Tính năng mới V4 | Bản Free | Bản Premium | Ghi chú |
|---|---|---|---|
| Cài đặt 2 cột, **6 ngôn ngữ**, Pen Settings mới, Export Studio PNG/JPG | ✅ | ✅ | Toàn bộ phần cốt lõi mở miễn phí cho mọi người dùng |
| **Version History**: xem & tạo Snapshot thủ công (tối đa 5 mốc) | ✅ | ✅ (`5 / 10 / 20` mốc) | Mở rộng giới hạn mốc lưu cho Premium |
| **Vẽ đè màn hình** & **Cửa sổ trình chiếu sạch** (`On-Air`) | ✅ | ✅ | Theo đúng đề xuất PDF tr. 14 để kéo người dùng giáo viên |
| **Eyedropper**, Khuông nhạc, Giãn khoảng trống, Writing Pane tự cuộn | ✅ | ✅ | Đáp ứng ngang/vượt Scrble Ink |
| **API & Agent AI** (BYOK, Thanh Chat, Tour 7 bước) | 🔒 Xem tab + giải thích | ✅ | Theo chốt từ PDF tr. 7 & tr. 14 (người dùng tự trả API key riêng) |
| **Ghi âm đồng bộ nét vẽ (Audio Sync)** | Tối đa 5 phút/bài | ✅ Không giới hạn | Điểm ăn tiền vượt Scrble |
| **OneDrive / Google Drive Sync** | ❌ | ✅ | Theo bảng Đợt 2 tr. 14 PDF |

---

## 4. Đặc tả Chi tiết Từng Phase

### Phase 1 (V4.1) — UI/UX Studio, 6 Ngôn ngữ, Settings 2 Cột & Nâng cấp Core Dialogs
*Mục tiêu: Dọn sạch toàn bộ lỗi thẩm mỹ/ngôn ngữ từ 5 ảnh thực tế, biến Export / History / Pen / Settings đạt chuẩn sản phẩm thương mại quốc tế.*

1. **Hệ thống Đa ngôn ngữ 6+ Ngôn ngữ (`FluentInk.UI/Services/Loc.*.cs`):**
   - Hỗ trợ **6 ngôn ngữ chính thức**: `vi` (Tiếng Việt), `en` (English), `ja` (日本語), `ko` (한국어), `zh-CN` (中文简体), `es` (Español), kèm chế độ `"auto"` nhận diện từ `CultureInfo.CurrentUICulture`.
   - Tách từ điển khỏi một file `Loc.cs` > 1000 dòng thành bộ cấu trúc sạch (`Loc.cs` + `Loc.Pack.cs` hoặc các partial `Loc.ViEn.cs`, `Loc.CjkEs.cs`) để dễ bảo trì.
   - Mở rộng `Loc.VerifyCompleteness` và `tools/VerifyStore` để **bắt buộc 100% key đều có bản dịch không rỗng ở cả 6 ngôn ngữ** (build/test fail nếu thiếu bất kỳ key nào ở ngôn ngữ thứ 3–6).
   - Loại bỏ toàn bộ chuỗi hardcoded trong `Workspace.PenButtons.cs`, `Workspace.Png.cs`, `Workspace.Templates.cs`, `Workspace.Handwriting.cs`, `Workspace.HandwritingSearch.cs`, `Workspace.Frames.cs`, `Workspace.PdfPages.cs`, `Workspace.Library.cs`.

2. **Thiết kế lại `FluentInk Settings` 2 cột (6 Tab) & `Pen Settings` (`Workspace.Settings.cs` [MODIFY], `Workspace.PenButtons.cs` [MODIFY]):**
   - Sửa helper UI: thêm `IconTextButton(label, glyph, action)` để mọi nút đều hiển thị đồng thời **Icon + Chữ rõ ràng** (fix triệt để lỗi 3 nút mất chữ ở ảnh 5).
   - **Layout 2 cột chuẩn Fluent 2 (`MinWidth = 680`, thu gọn 1 cột trên cửa sổ nhỏ):**
     - **Sidebar trái (~195px):** Logo nhỏ + 6 mục chọn tab có viền nhấn Teal bên trái:
       1. **`Chung` (`General`):** Chọn **6 ngôn ngữ**, Giao diện (`Hệ thống` / `Sáng` / `Tối`), Thư mục mặc định khi mở/lưu, Chế độ mở lại Onboarding / Guided Tour.
       2. **`Bút & Giấy` (`Pen & Paper`):** Nhúng trọn bộ **Pen Settings** mới (cỡ nét, làm mượt nét, **Đồ thị đường cong lực nhấn trực quan** vẽ bằng vector theo giá trị `0–100`, chọn từng cây bút, bật/tắt nút tẩy trên thân bút, gạch xóa, khoanh chọn, **tùy chọn Viết bằng ngón tay**, **Kéo chuột phải để tẩy 1 nét**, và thẻ **`Hướng dẫn Wacom / Huion / XP-Pen (Windows Ink)`**). *Ghi chú:* Khi bấm `Cài đặt bút…` từ menu File hoặc nút Bút, mở thẳng cửa sổ Settings trỏ sẵn vào Tab 2 này!
       3. **`Lưu trữ & Lịch sử` (`Storage & History`):** Chọn số mốc Version History giữ lại (`5 / 10 / 20`), bật/tắt tự lưu nháp, nút mở thư mục Log / Nháp.
       4. **`Nhận dạng OCR` (`Handwriting OCR`):** Quản lý mô hình VietOCR Offline (`~74 MiB`, SHA-256), xem dung lượng, tải/gỡ ngay với progress bar mượt.
       5. **`API & Agent AI`:** Gắn sẵn tab theo bản thiết kế PDF tr. 7 — ở bản Free hiện thẻ **Khóa Premium + giải thích rõ mô hình BYOK** (tiền API trả riêng cho nhà cung cấp) để sẵn sàng mở khóa hoàn toàn ở Phase 3.
       6. **`Trợ giúp & Giới thiệu` (`About & Help`):** Phiên bản FluentInk V4, phím tắt tóm tắt, nút chạy lại Onboarding/Tour, kiểm tra thư mục log.
   - **Đồng bộ màu FluentInk Teal cho `Slider` & `ToggleSwitch`:** Ghi đè `SliderThumbBackground*`, `SliderTrackValueFill*`, `ToggleSwitchFillOn*`, `ToggleSwitchStrokeOn*` trong `Dialog.Resources` và `View.Resources` để xóa hoàn toàn màu tím mặc định Windows.

3. **Nâng cấp `Export Studio` & `Quick Export` 1-Click (`Workspace.ExportHub.cs` [MODIFY], `Workspace.Png.cs` [MODIFY]):**
   - **Export Studio 2 cột (`Ctrl+E`):**
     - Cột trái: thẻ chọn định dạng (**`PNG`**, **`JPG`**, **`WebP`**, **`Sổ PDF`**, **`PDF đã chú thích`**, **`Tóm tắt PDF`**, **`Slide 16:9 PDF`**), tùy chọn vùng (`Trang hiện tại` / `Vùng nhìn` / `Vùng Lasso`), nền (`Trắng` / `Trong suốt` / `Nền bảng`), độ phân giải (`1×`, `2×`, `3×`), **Phạm vi trang** (`Tất cả` hoặc `Từ trang – Đến trang`).
     - Cột phải: **Live Preview Thumbnail** (render ảnh nhỏ `TileRenderer.RenderBitmap` bất đồng bộ vùng sẽ xuất để giáo viên kiểm tra trước khi bấm Xuất) + dung lượng pixel ước tính + **3 hành động:** **`Xuất tệp…`**, **`Sao chép ảnh` (Copy Bitmap vào Clipboard)**, **`In ấn (Print)`** (dùng WPF `PrintDialog` + render từng trang 300 DPI).
   - **Quick Export 1-click thực thụ (`ShowFileMenu` → `Xuất nhanh ▸`):**
     - Ghi nhớ cấu hình xuất gần nhất trong `AppSettingsData` (`LastPngScale`, `LastPngTransparent`, `LastNotebookPrintWhite`).
     - Bấm `Xuất ảnh PNG…` / `Xuất sổ thành PDF…` mở thẳng `SaveFileDialog` (không bật popup ComboBox cũ cứng tiếng Việt nữa), xuất xong hiện Toast xanh + nút `Mở thư mục`.

4. **Nâng cấp `Version History` (Snapshot Thủ công & Khôi phục Trực tiếp) (`LibraryStore.cs` [MODIFY], `Workspace.Library.cs` [MODIFY]):**
   - Xóa dấu `...` ở tiêu đề dialog; nâng cấp **Empty State** đẹp (có icon đồng hồ lịch sử + giải thích ngắn + nút **`Tạo mốc lưu ngay`**).
   - Lưu thêm metadata nhãn mốc (`snapshot-notes.json` bên cạnh `.fluentink-history/`) để giáo viên đặt tên mốc (vd `"Trước khi giải đề"`).
   - Hỗ trợ: **`Tạo Snapshot có ghi chú`**, **`Mở ở phiên mới`**, **`Lưu thành bản sao…`**, và **`Khôi phục vào sổ đang mở`** (trước khi ghi đè, tự động chụp snapshot bản hiện tại để không bao giờ mất công việc đang mở).

---

### Phase 2 (V4.2) — Lớp học Online, Livestream & Trình chiếu Đa màn hình
*Mục tiêu: Phục vụ giáo viên dạy Zoom, Google Meet, Microsoft Teams, TikTok LIVE, OBS không cần tích hợp API nền tảng bên thứ ba rườm rà (theo PDF tr. 12–13).*

1. **Cửa sổ Trình chiếu Sạch (`Clean Presenter Window`, `FluentInk.UI/PresenterWindow.cs` [NEW]):**
   - Mở cửa sổ WPF phụ chỉ hiển thị đúng mặt bảng sạch (không thanh công cụ, không menu, không dialog, đồng bộ camera/nét vẽ theo thời gian thực với bảng điều khiển của giáo viên).
   - Cho phép giáo viên chọn chiếu lên **Màn hình thứ 2 / Máy chiếu** hoặc dùng làm cửa sổ riêng để chọn trong **Zoom Share Window / OBS Window Capture / TikTok LIVE Studio** (trong khi giáo viên xem thanh công cụ, gợi ý hoặc ghi chú riêng ở màn hình chính).
2. **Chế độ Vẽ đè Màn hình (`Screen Annotation Overlay`, `FluentInk.UI/ScreenOverlayWindow.cs` [NEW]):**
   - Cửa sổ trong suốt toàn màn hình (`AllowsTransparency=True`, `Topmost=True`) dùng chung công cụ bút/highlight/laser/tẩy để vẽ trực tiếp lên slide PowerPoint, trình duyệt web, Google Drive.
   - Phím tắt toàn cục (`Ctrl+Shift+O` hoặc nút nổi nhỏ) chuyển tức thì giữa **Vẽ đè** ↔ **Bấm xuyên qua (`WS_EX_TRANSPARENT`)** để điều khiển app bên dưới.
3. **Chế độ An toàn Livestream (`On-Air Safe Mode` & `WDA_EXCLUDEFROMCAPTURE`):**
   - Nút **`Đang phát (On-Air)`** trên thanh công cụ: tự động ẩn Toast thông báo, ẩn tên tệp cá nhân/API key, khóa mở các dialog nhạy cảm khỏi màn hình trình chiếu.
   - Gọi Win32 `SetWindowDisplayAffinity(hwnd, 0x00000011 /* WDA_EXCLUDEFROMCAPTURE */)` (trên Windows 10 build 2004 trở lên) cho cửa sổ Cài đặt, API Key, hoặc ghi chú riêng của giáo viên để khung chia sẻ Zoom/OBS không bao giờ quay lọt thông tin nhạy cảm (kèm ghi chú trung thực trong UI: không chặn được chụp ảnh bằng điện thoại).

---

### Phase 3 (V4.3) — Trợ giảng AI (API BYOK, Thanh Chat & Agent Có Quyền Kiểm Soát)
*Mục tiêu: Triển khai đầy đủ bản vẽ kiến trúc AI ở PDF tr. 7–12, đặt an toàn & bảo mật làm cốt lõi.*

1. **Tab `API & Agent AI` hoàn chỉnh (`FluentInk.UI/Services/AiKeyVault.cs` [NEW], `AiProviderClient.cs` [NEW]):**
   - Mở khóa cho bản Premium; hỗ trợ cấu hình sẵn cho **Gemini**, **OpenAI**, **Claude**, **OpenRouter**, và URL tùy chỉnh cho **Ollama / LM Studio** (chạy offline trên máy không cần key).
   - **Lưu trữ bảo mật tuyệt đối:** Lưu API Key trong **Windows Credential Locker (`PasswordVault`)**, tuyệt đối không lưu vào `.fink`, `settings.json`, bản đồng bộ, nhật ký hay `crash.log`.
   - Hỗ trợ nhiều hồ sơ + mô hình dự phòng (fallback), tự tải danh sách mô hình kèm nhãn khả năng (`Đọc ảnh`, `Gọi công cụ`, `Streaming`), nút **`Kiểm tra key`** gửi yêu cầu ping nhỏ (không đính kèm ghi chú).
   - **Chi phí & Hạn mức:** Đếm token + ước tính chi phí tháng theo đơn giá người dùng nhập; **cảnh báo ở 80% và tự dừng hỏi xác nhận ở 100%**.
   - **Kiểm soát riêng tư & Pháp lý (Luật BVDLCN 91/2025 & Điều khoản Gemini):**
     - Hộp thoại đồng thuận lần đầu: xác nhận **đủ 18 tuổi**, cảnh báo rõ với **key Gemini miễn phí không gửi tên/bài làm học sinh**.
     - Cài đặt **`Xem trước dữ liệu gửi đi`**, **`Che tên riêng tự động`**, **`Cờ "Sổ này AI không được đọc"`**, và không bao giờ tự gửi file ghi âm.
2. **Thanh Chat Trợ giảng AI (`Ctrl+Shift+A`, `FluentInk.UI/Workspace.AiChat.cs` [NEW]):**
   - Panel bên phải rộng `360px` (kéo rộng `300–480px`), tự chuyển thành ngăn kéo đè trang khi cửa sổ `< 1000px`.
   - Ngữ cảnh thông minh theo phạm vi chọn: **Vùng khoanh Lasso** → **Trang hiện tại** → **Cả sổ** (gửi ảnh vùng chọn nếu model hỗ trợ Vision, hoặc fallback gửi chữ OCR + báo rõ cho người dùng).
   - **Phân tầng 4 mức quyền & An toàn Prompt Injection:**
     - **Đọc** *(chạy ngay)*: Tóm tắt, giải thích, dịch, rút ý chính.
     - **Soạn** *(thẻ Xem trước + Chèn / Sửa / Bỏ — chèn xong Undo được)*: Dàn ý bài giảng, 5 câu trắc nghiệm, đáp án, toán sang LaTeX.
     - **Sửa** *(hỏi duyệt từng đợt, mọi lệnh qua Undo stack chuẩn)*.
     - **Ra ngoài** *(xác nhận từng lần)*: Xuất PDF.
     - **Cấm tuyệt đối:** Xóa vĩnh viễn tệp, đọc API key, tự đăng lên MXH (Zoom/TikTok/Facebook), tự chấm điểm chốt học sinh; chặn thực thi chỉ dẫn nằm trong nội dung PDF/ảnh người dùng nạp vào (`data-only fencing`), giới hạn tối đa **8 bước/lượt**; xử lý chuẩn mã lỗi `401/403`, `429` (backoff tối đa 3 lần), `5xx` (đề nghị fallback).
3. **Tour Hướng dẫn Lấy API Key 7 Bước (`Workspace.AiTour.cs` [NEW]):**
   - Tái sử dụng hệ thống Spotlight Tour của V3 với 7 bước hướng dẫn lấy Gemini API key (`aistudio.google.com/apikey`), tự giữ bước hiện tại và gợi ý cách sửa nếu bước `Kiểm tra` bị lỗi (thiếu ký tự, hết lượt, mất mạng).

---

### Phase 4 (V4.4) — Nâng cấp Canvas Vượt Scrble, Ghi âm Đồng bộ & Cloud Storage
*Mục tiêu: Hoàn thiện toàn bộ phần còn lại của PDF lộ trình để vượt hẳn Scrble Ink trên Windows.*

1. **Nâng cấp Viết, Màu sắc, Text & Giãn khoảng trống (`FluentInk.UI/`):**
   - **7 màu nhanh** trên thanh công cụ + công cụ **Hút màu (`Eyedropper`)** + nút **bút thứ 4 (`Pencil / Brush`)** + tùy chọn **kéo chuột phải để tẩy 1 lần**.
   - **Writing Pane tự cuộn (Auto-Advance):** khi nét bút chạm ~**80% bề rộng** khung `WritingZoom`, tự dịch khung nhìn sang phải; chạm lề dòng thì tự xuống dòng tiếp theo.
   - **Giãn khoảng trống dọc (`Space Insert/Collapse`):** kéo chia tách/đẩy toàn bộ nét vẽ + đối tượng bên dưới một mốc `Y` để chèn thêm chỗ giải bài trên trang dài.
   - **Rich Text Box:** thêm Font, `Bold`, `Italic`, `Underline` cho `CanvasObjectKind.Text`.
2. **Hình học, Giấy, Tiêu đề OCR & Tìm kiếm Nền (`FluentInk.InkEngine/`):**
   - Mở rộng từ 11 lên **34 hình mẫu vector**; bổ sung công cụ tự động nắn hình có tùy chọn **chỉ nhận đường thẳng** + Undo trả nguyên nét gốc.
   - Thêm mẫu giấy **Khuông nhạc (Music Staff)**, cho phép **nạp ảnh/SVG làm mẫu giấy riêng** hoặc lưu trang hiện tại thành Template.
   - **Tiêu đề tự động (Auto-Title OCR)** khi viết vào vùng đầu trang + **Ink → Text thay thế trực tiếp nét vẽ** (có Undo) + **Tìm chữ trong nội dung PDF gốc** kết hợp **lập chỉ mục chữ viết tay nền** khi máy nghỉ.
   - Nâng **Library** hỗ trợ thêm chế độ **Xem lưới Thumbnail** (render & cache ảnh bìa `.fink`/`PDF`).
3. **Ghi âm Đồng bộ Nét vẽ (`Audio Sync`, `FluentInk.InkEngine/AudioSyncStore.cs` [NEW]):**
   - Ghi âm bài giảng bằng Microphone (`NAudio` / `Windows.Media.Capture`), lưu mốc thời gian khớp với timestamp từng nét chữ (`InkPoint.Timestamp`).
   - Chạm vào nét chữ bất kỳ khi xem lại → **tua audio phát đúng đoạn giảng lúc viết nét đó**.
4. **Kết nối Cloud Giới hạn Quyền (`OneDrive` & `Google Drive`):**
   - Tích hợp kết nối tùy chọn (mỗi dịch vụ bật/tắt riêng trong Cài đặt, lưu token qua Credential Locker) dùng phạm vi hẹp nhất theo PDF tr. 14: **OneDrive** (`Files.ReadWrite.AppFolder`) và **Google Drive** (`drive.file`).

---

## 5. Ràng buộc Kỹ thuật & Kế hoạch Kiểm thử (Verification Plan)

### Ràng buộc tương thích bắt buộc
- Giữ nguyên cấu trúc `.fink` v1.1–v1.4 (các trường mới ở v1.5 như `SnapshotNote`, `TextStyle`, `AudioTrackRef` phải là trường tùy chọn tương thích ngược hoàn toàn).
- Giữ nguyên toàn bộ reflection hooks và assertion trong `tools/Verify`, `tools/VerifyStore`, và `tools/VerifyRecovery` (đặc biệt: `_activeNotice`, `"Khôi phục"` ở `Workspace.Drafts.cs`, `_layerDialog`, `_searchDialog`, `_pinDialog`, `WritePng` 60% alpha).

### Kiểm thử tự động sau mỗi Phase
1. **Build Release sạch 0 cảnh báo / 0 lỗi:**
   ```powershell
   dotnet build FluentInk.sln -c Release
   ```
2. **Chạy toàn bộ bộ kiểm thử lõi & Store (`VerifyStore` bắt buộc pass kiểm tra 100% key cả 6 ngôn ngữ ở Phase 1):**
   ```powershell
   dotnet run --project tools/Verify -c Release --no-build
   dotnet run --project tools/VerifyStore -c Release --no-build
   ```
3. **Chạy `VerifyRecovery` các chế độ (`--v4`, `recovery`, `--lock`, `--pen`, `--png`, `--writing`, `--profile`, `--gestures`, `--templates` + các mode mới từng Phase):**
   - Phase 1: kiểm tra cấu hình 2 cột Settings, đầy đủ 6 ngôn ngữ `Loc`, Export Studio JPG/WebP/PNG + quick export, Version History tạo snapshot thủ công + khôi phục trực tiếp.
   - Phase 2: kiểm tra `CleanPresenterWindow` render sync & `On-Air` mode.
   - Phase 3: kiểm tra `PasswordVault` key isolation (key không bao giờ lọt vào `.fink` hoặc log), giới hạn token 80%/100%, Agent tool gate & Prompt Injection fence.
   - Phase 4: kiểm tra 34 hình mẫu, giãn khoảng trống `Space Insert` Undo/Redo, và round-trip `.fink` với audio sync timestamps.
