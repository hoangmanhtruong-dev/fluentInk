# Hướng dẫn Submit Microsoft Store · FluentInk V4.0.0.0 & Add-on Premium

Tài liệu hướng dẫn từng bước điền form **Microsoft Partner Center** cho bản phát hành **FluentInk V4.0.0.0** và gói mua một lần **Add-on (`fluentink-premium`)**, kèm các đoạn nội dung chuẩn tiếng Anh & tiếng Việt để copy-paste trực tiếp.

---

## 0. Checklist trước khi mở Partner Center

1. **Gói MSIX cần upload:**
   - Đường dẫn: `artifacts/msix/MTDStudio.FluentInk_4.0.0.0_x64.msix`
   - Dung lượng: `88,256,855` bytes (~84.2 MB, self-contained `win-x64`)
   - SHA-256: `D2920480FB151B9BD43937576037530A37076675867D10CD0D527F2963F19474`
   - Trạng thái ký: `Signed : False` (đúng chuẩn để Microsoft Store tự ký khi phát hành)
2. **Thông tin định danh gói (khớp với `AppxManifest.xml` trong MSIX):**
   - Package Identity Name: `MTDStudio.FluentInk`
   - Publisher ID: `CN=F6CFEAEE-C755-4C7E-BDC5-FD89DA169656`
   - Publisher Display Name: `MTD Studio`
   - Package Version: `4.0.0.0` (`x64`)
3. **Privacy Policy URL công khai (Bắt buộc — Store Policy 10.5):**
   - Mở file [PRIVACY_POLICY.md](PRIVACY_POLICY.md) vừa tạo, đăng lên GitHub repo công khai hoặc GitHub Pages / website của bạn để lấy một **URL HTTPS trực tiếp** (ví dụ: `https://<username>.github.io/fluentink/privacy` hoặc link GitHub raw/pages chính thức).
   - Bên trong app đã có sẵn hộp thoại đọc ngoại tuyến tại **Cài đặt (`Ctrl+,`) → Trợ giúp & Giới thiệu → Chính sách quyền riêng tư**, nhưng ô *Privacy policy URL* trên Partner Center vẫn **bắt buộc** phải là URL HTTPS hợp lệ truy cập được từ bên ngoài.
4. **Ảnh chụp màn hình & Icon (Đã tạo sẵn đầy đủ trong `packaging/StoreAssets/`):**
   - **Icon App chính (Free · 300×300):** `packaging/StoreAssets/Icons/FluentInk_Free_300x300.png`
   - **Icon Add-on (`fluentink-premium` · 300×300):** `packaging/StoreAssets/Icons/FluentInk_Premium_300x300.png` (viền vàng + huy hiệu `PREMIUM` phân biệt rõ với bản Free)
   - **5 Ảnh Screenshot Store (`1920×1080` PNG):** Đã tạo sẵn trong `packaging/StoreAssets/Screenshots/` (xem **PHẦN D** bên dưới để lấy phụ đề copy-paste cho từng ảnh).

---

## PHẦN A — Điền App Submission (FluentInk V4.0.0.0)

Trên Partner Center: **Apps and games → FluentInk → Start your submission** (tạo Submission mới cho V4.0.0.0).

### Mục 1: Pricing and availability

| Trường trên Partner Center | Giá trị điền | Ghi chú |
|---|---|---|
| **Markets** | `All markets` (hoặc chọn 7 thị trường ưu tiên: VN, US, GB, DE, JP, CA, AU) | Mặc định nên mở toàn bộ thị trường để user khắp nơi tải miễn phí. |
| **Visibility** | Đợt 1 test thật: **`Private audience`** → Sau khi pass test IAP: **`Public`** | Khi dùng `Private audience`, thêm email tài khoản Microsoft Store của bạn/nhóm test để thử luồng mua Add-on thật ([STORE_RELEASE.md](STORE_RELEASE.md)). |
| **Discoverability** | `Make this product available and discoverable in the Store` (khi Public) | Khi đang `Private audience` thì giữ cấu hình Private audience tương ứng. |
| **Schedule** | `Publish immediately after certification` | Hoặc chọn thủ công nếu muốn tự bấm nút Publish. |
| **Pricing · Base price** | **`Free`** | App chính tải miễn phí, bán nâng cấp qua Add-on `fluentink-premium`. |
| **Free trial** | `No free trial` | Bản Free dùng vĩnh viễn không giới hạn thời gian. |
| **Sale pricing** | Không đặt | — |

---

### Mục 2: Properties

| Trường trên Partner Center | Giá trị điền |
|---|---|
| **Category** | **`Productivity`** |
| **Subcategory** | **`Notes`** (nếu có tùy chọn thứ 2 thì chọn `Education`) |
| **Privacy policy URL** | Dán URL HTTPS công khai trỏ tới nội dung [PRIVACY_POLICY.md](PRIVACY_POLICY.md) |
| **Website / Support URL** | URL trang chủ / GitHub repository hoặc trang hỗ trợ chính thức của MTD Studio |
| **Support contact info (Email)** | Email hỗ trợ hợp lệ của bạn / MTD Studio (bắt buộc nếu hiển thị liên hệ hỗ trợ) |
| **Product declarations → In-app purchases** | ✅ **Tích chọn** (*This product contains in-app purchases*) — vì app có Add-on `fluentink-premium`. |
| **Product declarations → Requires an external service/account** | Không cần tích (hoặc giữ mặc định No — app chạy hoàn toàn offline, chỉ có mục tùy chọn nâng cao AI BYOK cho user tự nhập key riêng). |
| **Hardware preferences** | Khuyến nghị **Keyboard, Mouse, Touch, Active Pen (Optional)** — không đánh dấu *Required* cho Pen để máy laptop thường vẫn tải và dùng bình thường. |
| **System requirements (Minimum / Recommended)** | Minimum: Windows 10 version 22H2 (Build 19045), x64, 4 GB RAM · Recommended: 8 GB RAM, Active Pen / Touchscreen. |

---

### Mục 3: Age ratings (IARC)

Điền bảng khảo sát IARC theo đúng các mục sau:

| Nhóm câu hỏi trong IARC | Câu trả lời | Lý do khớp với code V4.0 |
|---|---|---|
| **Category** | **Utility, Productivity, Communication, or Other** | Ứng dụng ghi chú bảng viết tay & PDF. |
| **Violence / Sexual / Profanity / Substances / Gambling / Horror** | **No** cho tất cả | App không đi kèm nội dung giải trí/bạo lực; chỉ xử lý tài liệu do chính user mở. |
| **Users interact or share content online (User-to-User)?** | **No** | App không có chat, mạng xã hội, phòng học online hay thư viện cộng đồng. Chỉ xuất tệp cục bộ. |
| **Shares user's physical location?** | **No** | Không xin quyền Location (`location`). |
| **Allows purchase of digital goods (In-App Purchases)?** | **Yes** | Có 1 gói nâng cấp mua đứt `fluentink-premium` qua Microsoft Store. Không có loot box / gacha. |
| **Unrestricted web browser?** | **No** | Không nhúng trình duyệt web. |

*(Kết quả IARC thường sẽ ra **3+ / Everyone / E**).*

---

### Mục 4: Packages

1. Kéo thả hoặc bấm Browse chọn tệp:
   `artifacts/msix/MTDStudio.FluentInk_4.0.0.0_x64.msix`
2. Chờ Partner Center upload & kiểm tra sơ bộ xong, đối chiếu thông số hiển thị trên bảng Packages:
   - **Version:** `4.0.0.0`
   - **Architecture:** `x64`
   - **Device families:** `Windows.Desktop` (`10.0.19045.0`+)
   - **Languages detected:** `vi-VN`, `en-US`, `ja-JP`, `ko-KR`, `zh-CN`, `es-ES` (đủ 6 ngôn ngữ)
   - **Capabilities detected:** `internetClient`, `runFullTrust`, `microphone`, `webcam`
3. **Device family availability:** Tích `Windows 10/11 Desktop`.

---

### Mục 5: Store listings (Nội dung hiển thị trên Store)

Nên thêm **ít nhất 2 listing**: **`English (United States)` (`en-US`)** *(bắt buộc/rất quan trọng vì reviewer Microsoft đọc tiếng Anh)* và **`Vietnamese` (`vi-VN`)**. Nếu muốn tối ưu ASO cho 4 thị trường còn lại (`ja-JP`, `ko-KR`, `zh-CN`, `es-ES`), có thể thêm listing tương ứng dựa theo 2 bản dưới.

#### 5A. Store listing — English (`en-US`) (Copy-paste trực tiếp)

- **Product name:** `FluentInk`
- **Short description:**
  > Offline-first handwriting whiteboard, infinite canvas, and PDF annotation studio for Windows with active stylus & mouse support.
- **Description:**
  ```text
  FluentInk is a fast, offline-first handwriting whiteboard and PDF annotation studio built natively for Windows Ink and Direct2D. Designed for teachers, lecturers, engineers, and students, FluentInk combines an infinite canvas whiteboard with printable page layouts and long-PDF markup—with zero mandatory accounts, zero ads, and no subscription.

  KEY FREE FEATURES
  • Smooth Low-Latency Ink: Pen, Fountain Pen, Pencil, Marker highlighter, whole-stroke & segment Erasers, and Lasso move/resize/recolor.
  • Eye-Friendly Default Chalkboard: Launches on a crisp ChalkGreen grid canvas with 7 adaptive high-contrast chalk colors (also supports Cream, Classic White, and 10 paper templates including Ruled, Grid, Dots, School Grid, Handwriting Practice, Grading Book, and Music Staff).
  • Two-Sidebar Workspace: Clean floating pen bar on top, collapsible Right Tools Rail (46px ↔ 236px), Left File & Settings Drawer, plus Focus Mode (Tab) and 5 concurrent session tabs.
  • Precision Geometry & Math: Virtual Ruler (rotate with scroll/drag), 34 built-in vector templates (2D axes, triangles, 3D solids, unit circle, sine wave, Venn), Smart Shape Snap, Zoom Writing Box, Eyedropper, and Insert/Collapse Vertical Space.
  • PDF Markup & Text Search: Annotate PDFs up to 14 pages in Free, search handwritten ink & PDF text across 6 languages, extract offline Vietnamese/English handwriting (VietOCR), insert PNG/JPEG/BMP/WebP/Markdown/Camera photos, and render offline LaTeX math equations.
  • Safe Local Storage & Security: AES-GCM password/PIN encryption for `.fink` files, automatic crash recovery checkpoints, Export Studio (1x–3x PNG, PDF, Print), and 6-language UI (English, Vietnamese, Japanese, Korean, Simplified Chinese, Spanish).

  FLUENTINK PREMIUM (ONE-TIME PURCHASE — NO SUBSCRIPTION)
  Unlock forever via the `fluentink-premium` in-app purchase:
  • Fullscreen Presentation Mode (F5) with Laser Pointer, Spotlight, and 3-second fading ink
  • Annotate PDFs of 15+ pages, plus insert blank pages, rotate, and reorder PDF pages
  • True OLED Black Paper & Virtual Protractor / Compass (P)
  • AI Teaching Assistant (Bring-Your-Own-Key multi-provider streaming & math insertion)
  • Unlimited Audio Sync Recording paired to ink strokes (> 5 minutes)
  • 10–20 Version History snapshots plus Library Folders and Tags
  • Export 16:9 Presentation Frames directly to PDF
  ```
- **What's new in this version (V4.0):**
  ```text
  • New symmetric two-sidebar workspace: collapsible Right Tools & Teaching Rail + Left File & Settings Drawer with inline Recent Files
  • New eye-friendly ChalkGreen Grid default board with 7 adaptive chalk ink colors & clean 2.5 DIP default pens
  • Up to 5 concurrent notebook tabs with instant switching & background draft recovery
  • 34 geometric & STEM templates, Smart Shape Snap, Zoom Writing Box, and Vertical Space shifter
  • Export Studio with live preview, Audio Sync embedded in .fink v1.4, offline LaTeX math rendering, and AI Teaching Assistant (BYOK)
  • Full 6-language localization (English, Vietnamese, Japanese, Korean, Simplified Chinese, Spanish) + built-in Privacy Policy viewer
  ```
- **Product features (tối đa 20 mục, khuyến nghị điền 8 dòng):**
  1. `Native Windows Ink & Direct2D rendering on infinite or paged (A4, Letter, 16:9) canvases`
  2. `Eye-friendly ChalkGreen, Cream, White, and OLED boards with 10 paper templates`
  3. `Two-sidebar layout + Focus Mode (Tab) and 5 concurrent session tabs`
  4. `34 geometric/STEM templates, Smart Shape Snap, Virtual Ruler, and Protractor`
  5. `PDF annotation, TOC bookmarks, thumbnail reordering, and full-text + handwriting search`
  6. `Audio Sync Recording linked to strokes & Clean Presenter / Screen Overlay tools`
  7. `Offline LaTeX equation renderer, camera capture, and AES-GCM password/PIN protection`
  8. `Optional BYOK AI Teaching Assistant & 6-language UI — offline-first, no subscription`
- **Search terms (tối đa 7 cụm từ khóa):**
  1. `handwriting notes`
  2. `whiteboard`
  3. `pdf annotator`
  4. `stylus notebook`
  5. `infinite canvas`
  6. `surface pen`
  7. `offline notes`

#### 5B. Store listing — Tiếng Việt (`vi-VN`) (Copy-paste trực tiếp)

- **Product name:** `FluentInk`
- **Short description:**
  > Bảng viết tay vô tận và studio chú thích PDF chạy offline cho Windows — tối ưu dạy học online, hỗ trợ bút cảm ứng và chuột.
- **Description:**
  ```text
  FluentInk là ứng dụng bảng trắng viết tay và chú thích PDF chạy ngoại tuyến (offline-first), được xây dựng bằng Windows Ink và Direct2D cho tốc độ mượt và độ trễ cực thấp. Phù hợp cho giáo viên dạy trực tuyến, kỹ sư và sinh viên — không quảng cáo, không bắt buộc đăng nhập và không thu phí thuê bao.

  TÍNH NĂNG MIỄN PHÍ NỔI BẬT
  • Bút viết mượt độ trễ thấp: Bút bi, Bút máy (có thanh đậm), Bút chì, Bút dạ quang, Tẩy nguyên nét / Tẩy đoạn và Khoanh chọn Lasso để di chuyển, thu phóng, đổi màu.
  • Bảng xanh rêu dịu mắt mặc định: Mở sẵn bảng xanh rêu (ChalkGreen) kẻ ô vuông mịn cùng 7 màu phấn tự thích ứng độ tương phản cao; hỗ trợ thêm giấy Kem ấm, Trắng, cùng 10 mẫu kẻ giấy (ô li tiểu học, luyện chữ, chấm bi, khuông nhạc...).
  • Giao diện 2 Sidebar gọn gàng: Thanh công cụ viết nổi tối giản, Sidebar công cụ bên phải thu gọn/mở rộng linh hoạt, Ngăn kéo Tệp bên trái và tối đa 5 tab phiên ghi chú chạy song song.
  • Bộ hình học & Toán–Lý–Hóa: Thước thẳng ảo (xoay góc tự do), 34 hình mẫu vector, tự động nắn hình (Smart Shape), Khung viết phóng to, Hút màu và Giãn/thu hẹp khoảng trống dọc.
  • Chú thích PDF & Tìm chữ viết tay: Hỗ trợ PDF miễn phí tới 14 trang, tìm kiếm chữ viết tay + chữ PDF bằng 6 ngôn ngữ, nhận dạng chữ viết tiếng Việt offline (VietOCR), chèn ảnh / Camera / công thức Toán LaTeX offline.
  • Bảo mật & Phục hồi an toàn: Đặt mật khẩu/PIN mã hóa AES-GCM cho tệp .fink, tự động lưu nháp chống mất bài khi tắt đột ngột, Export Studio xuất PNG (1x–3x), PDF và In ấn.

  FLUENTINK PREMIUM (MUA MỘT LẦN TRỌN ĐỜI — KHÔNG THUÊ BAO)
  Mở khóa toàn bộ qua gói Add-on `fluentink-premium` trong ứng dụng:
  • Trình chiếu toàn màn hình (F5) với Tia Laser, Đèn Spotlight và Mực tự tan sau 3 giây
  • Chú thích PDF từ 15 trang trở lên, chèn trang trắng, xoay và sắp xếp lại trang PDF
  • Nền giấy OLED đen tuyền & Thước đo góc / Compa ảo (P)
  • Trợ giảng AI thông minh (BYOK — tự dùng API Key riêng từ nhiều nhà cung cấp)
  • Ghi âm đồng bộ bài giảng không giới hạn thời lượng (> 5 phút)
  • Lưu giữ 10–20 mốc Lịch sử phiên bản & quản lý Thư mục / Thẻ trong Thư viện
  • Xuất trực tiếp các khung slide 16:9 thành tài liệu PDF
  ```
- **What's new in this version (V4.0):**
  ```text
  • Giao diện mới 2 Sidebar đối xứng: Sidebar công cụ bên phải + Ngăn kéo Tệp & Cài đặt bên trái
  • Mặc định Bảng xanh rêu + Lưới ô vuông + 7 màu phấn sáng dịu mắt và nét bút gọn 2.5 DIP
  • Chạy song song 5 tab phiên ghi chú với cơ chế tự lưu nháp an toàn
  • Bổ sung 34 mẫu hình học, Khung viết phóng to, Ghi âm đồng bộ nhúng file .fink v1.4, Chèn công thức LaTeX offline và Trợ giảng AI (BYOK)
  • Hỗ trợ đầy đủ 6 ngôn ngữ (Tiếng Việt, Anh, Nhật, Hàn, Trung, Tây Ban Nha) & trang xem Chính sách quyền riêng tư ngay trong app
  ```
- **Search terms (tối đa 7 cụm từ):** `bảng viết tay`, `chú thích pdf`, `ghi chú bút cảm ứng`, `dạy học online`, `bảng xanh`, `fluentink`, `vẽ sơ đồ`

---

### Mục 6: Submission options → **Notes for certification** (CỰC KỲ QUAN TRỌNG)

Copy nguyên văn đoạn tiếng Anh dưới đây vào ô **Notes for certification** để tránh bị reviewer đánh lỗi hiểu nhầm về `runFullTrust`, `microphone`, `webcam`, `internetClient` và `IAP`:

```text
Thank you for reviewing FluentInk V4.0.0.0! Here are technical and testing notes for certification:

1. Offline-First & No Account Required:
   - FluentInk works completely offline out-of-the-box with no login required. Users can draw on the default ChalkGreen grid board, manage 32 layers, insert 34 shape templates, search handwritten notes, and open/annotate PDFs (up to 14 pages in Free) immediately.

2. Capability Justifications:
   - rescap:runFullTrust: FluentInk is a .NET 10 WPF desktop application hosting Windows Ink & Direct2D via UWP XAML Islands (IDesktopWindowXamlSourceNative) and opening/saving user-selected local `.fink` and `.pdf` files.
   - microphone: Used ONLY when the user explicitly clicks the Audio Sync Recording button (Right Tools Sidebar -> Microphone icon) to record voice narration locally synced with ink strokes. No background listening occurs.
   - webcam: Used ONLY when the user explicitly clicks Insert (+) -> Camera to capture a photo into their local notebook via Windows CameraCaptureUI.
   - internetClient: Used ONLY on user demand for (a) downloading optional Vietnamese OCR (VietOCR) ONNX model weights from Hugging Face over HTTPS with SHA-256 verification (Settings -> Handwriting OCR), or (b) optional Bring-Your-Own-Key (BYOK) requests to the user's chosen AI provider after the user enters their own API key in Settings -> AI.

3. In-App Purchase Testing (`fluentink-premium`):
   - To view the Premium purchase/restore dialog, open Left File Drawer (top-left folder icon on the toolbar) -> "FluentInk Premium", or trigger a gated tool such as Presentation Mode (F5) or Protractor (P) on the Right Tools Sidebar.

4. Built-in Privacy Policy:
   - Accessible anytime offline via Left File Drawer -> Settings (Ctrl+,) -> Help & About -> "Privacy Policy".
```

---

## PHẦN B — Tạo & Điền Add-on Submission (`fluentink-premium`)

Trên Partner Center: vào trang tổng quan app **FluentInk → Add-ons → Create a new add-on**.

### Bước 1: Chọn loại Add-on & Product ID (BẮT BUỘC CHÍNH XÁC TỪNG KÝ TỰ)

| Trường | Giá trị bắt buộc | Khớp với code nào |
|---|---|---|
| **Add-on type** | **`Durable`** *(Developer-managed hay Store-managed durable: chọn `Durable` — KHÔNG chọn `Consumable` hay `Subscription`)* | `GetAssociatedStoreProductsAsync(["Durable"])` trong `MicrosoftStorePremium.cs:66` |
| **Product ID** | **`fluentink-premium`** *(viết thường toàn bộ, có dấu gạch ngang, không khoảng trắng)* | `internal const string OfferToken = "fluentink-premium";` trong `MicrosoftStorePremium.cs:10` |

### Bước 2: Properties của Add-on

| Trường trên Partner Center | Giá trị điền |
|---|---|
| **Product lifetime** | **`Forever`** *(sở hữu vĩnh viễn sau 1 lần mua)* |
| **Content type** | `Electronic software download` *(hoặc mục tương đương cho tính năng mở khóa trong app)* |

### Bước 3: Pricing and availability của Add-on

| Trường | Giá trị đề xuất | Ghi chú |
|---|---|---|
| **Distribution and visibility** | `Available in the Store, but can only be purchased in the app` (hoặc `Available and discoverable`) | Đảm bảo người dùng bấm nút **Mua** ngay trong hộp thoại Premium của app được. *(Lưu ý: nếu app chính đang ở chế độ `Private audience` để test trước, chỉ định đúng nhóm test cho Add-on hoặc giữ đồng bộ theo hướng dẫn Partner Center).* |
| **Schedule** | `Make available as soon as it passes certification` | — |
| **Base price** | **`US$5.99`** *(tương ứng cột US trong `docs/MARKET_AND_ASO.md`)* | Bật **Market-specific pricing** nếu muốn tinh chỉnh giá đẹp theo từng nước: |

**Bảng giá Market Override gợi ý (từ `docs/MARKET_AND_ASO.md`):**
- **United States (US):** `$5.99`
- **Vietnam (VN):** `129.000 ₫` (chọn tier gần nhất trong Partner Center, thường ~`125.000 ₫` – `135.000 ₫`)
- **Eurozone (DE, FR, ES...):** `€5.49`
- **United Kingdom (GB):** `£4.49`
- **Japan (JP):** `¥800`
- **Canada (CA):** `CA$7.49`
- **Australia (AU):** `AU$8.49`

### Bước 4: Age ratings của Add-on
- Chọn **`Use the same age ratings as the parent product`** (kế thừa xếp hạng IARC từ app chính FluentInk).

### Bước 5: Store listings của Add-on

Thêm tối thiểu 2 ngôn ngữ **`en-US`** và **`vi-VN`** (khớp 100% với thông báo `Premium.BenefitsBody` trong app):

#### Add-on Listing — English (`en-US`)
- **Title:** `FluentInk Premium`
- **Description:**
  ```text
  Unlock all advanced teaching, PDF, and productivity tools in FluentInk with a single one-time purchase (no subscription):

  • Fullscreen Presentation Mode (F5) with Laser Pointer, Spotlight, and 3-second fading ink
  • Annotate PDFs of 15+ pages, plus insert blank pages, rotate, and reorder PDF pages
  • True OLED Black Paper & Virtual Protractor / Compass (P)
  • AI Teaching Assistant (Bring-Your-Own-Key multi-provider streaming & math insertion)
  • Unlimited Audio Sync Recording linked to handwritten strokes (> 5 minutes)
  • 10–20 Version History Snapshots plus Library Folders and Tags
  • Export 16:9 Presentation Frames directly to PDF
  ```
- **Icon:** Upload tệp `packaging/StoreAssets/Icons/FluentInk_Premium_300x300.png` (`300 × 300 px` PNG, có viền vàng + nhãn `PREMIUM`).

#### Add-on Listing — Tiếng Việt (`vi-VN`)
- **Title:** `FluentInk Premium`
- **Description:**
  ```text
  Mở khóa trọn đời toàn bộ tính năng giảng dạy, PDF dài và AI nâng cao trong FluentInk chỉ với một lần mua (không thuê bao định kỳ):

  • Trình chiếu toàn màn hình (F5) với Tia Laser, Đèn Spotlight và Mực tự tan sau 3 giây
  • Chú thích PDF từ 15 trang trở lên, chèn trang trắng, xoay và sắp xếp lại trang PDF
  • Nền giấy OLED đen tuyền & Thước đo góc / Compa ảo (P)
  • Trợ giảng AI thông minh (BYOK — tự cấu hình API Key nhiều nhà cung cấp)
  • Ghi âm đồng bộ bài giảng không giới hạn thời lượng (> 5 phút)
  • Lưu giữ 10–20 mốc Lịch sử phiên bản & quản lý Thư mục / Thẻ Thư viện
  • Xuất các khung slide 16:9 thành tài liệu PDF
  ```
- **Icon:** Upload tệp `packaging/StoreAssets/Icons/FluentInk_Premium_300x300.png` (`300 × 300 px` PNG, có viền vàng + nhãn `PREMIUM`).

### Bước 6: Notes for certification của Add-on

```text
This Durable add-on (`fluentink-premium`, Lifetime: Forever) unlocks FluentInk's Premium features in-app via Windows.Services.Store (`StoreContext.RequestPurchaseAsync`).
To trigger and verify the purchase/restore UI inside FluentInk:
1. Open the Left File Drawer (top-left folder icon on the floating toolbar) -> click "FluentInk Premium", OR
2. Press F5 (Presentation Mode), P (Protractor), or Ctrl+Shift+A (AI Assistant) to open the upgrade modal.
3. Click "Buy · <price>" to test purchase, or "Restore Purchase" to re-verify license state.
```

---

## PHẦN C — Thứ tự Submit & Nghiệm thu Store chuẩn (Khuyến nghị)

1. **Chạy Windows App Certification Kit (WACK) trên máy (nếu đã cài Windows SDK `appcert.exe`):**
   - Cài tạm gói thử hoặc chạy WACK để chắc chắn pass toàn bộ bài kiểm tra API & đóng gói trước khi đẩy lên Partner Center.
2. **Submit Add-on `fluentink-premium` trước (hoặc song song):**
   - Add-on cần được duyệt/publish (hoặc ở trạng thái hoạt động trong hệ thống Store) thì API `GetAssociatedStoreProductsAsync(["Durable"])` bên trong app mới trả về giá `offer.Price` và hiện nút **Buy / Mua**.
3. **Đợt 1 — Submit App V4.0.0.0 ở chế độ `Private audience`:**
   - Tự cài từ link Private Store bằng tài khoản Microsoft thử nghiệm của bạn trên Windows.
   - Thực hiện đủ 6 ca nghiệm thu thực tế trong [STORE_RELEASE.md](STORE_RELEASE.md) (cài mới Free → hủy checkout → mua thật / promo code → gỡ app cài lại & bấm **Khôi phục giao dịch** → ngắt mạng test cache offline).
4. **Đợt 2 — Đổi Visibility sang `Public`:**
   - Sau khi bản `Private audience` chạy trơn tru 100%, tạo Submission chuyển Visibility sang **`Public`** để phát hành rộng rãi trên Microsoft Store.

---

## PHẦN E — Cập nhật bản `V4.1.0.0` (Tăng trưởng Traffic, Review & Native ARM64)

- **Hai gói MSIX cần upload cùng lúc vào mục Packages của Submission V4.1:**
  - **`x64`:** `artifacts/msix/MTDStudio.FluentInk_4.1.0.0_x64.msix` (`88,260,943` bytes · `84.2 MB` · SHA-256 `0B608B4FC9CE831C30916A410B5ACDC685D0F1916216B601F03797A38781F63F`)
  - **`arm64`:** `artifacts/msix/MTDStudio.FluentInk_4.1.0.0_arm64.msix` (`83,368,415` bytes · `79.5 MB` · SHA-256 `472909B153666E2E86558FE408EDE8B40B6B8671344D1955F1D32B42922BB507`) — chạy native trên Surface Pro 11 / Snapdragon Copilot+ PC.
- **Video Demo Trailer (25s · 1920×1080 H.264/AAC) & Thumbnail:**
  - **Trailer MP4:** `packaging/StoreAssets/Trailer/FluentInk_V41_Trailer_25s.mp4` (`25.0s`, `30 fps`, `1920×1080`, `H.264 yuv420p` + stereo `AAC 48 kHz`)
  - **Thumbnail PNG:** `packaging/StoreAssets/Trailer/FluentInk_V41_Trailer_Thumb.png` (`1920×1080` PNG)
- **What's new in V4.1 (`en-US`):**
  ```text
  • Added native Windows ARM64 package for Surface Pro 11 & Snapdragon Copilot+ PCs
  • New one-click Sample Lesson Board (Left File Drawer & Settings -> Help) with vector shapes & offline LaTeX math
  • Gentle one-time in-app Microsoft Store rating prompt + direct Rate button in Settings -> Help & About
  • Upgraded Marketing Showcase screenshots across English & Vietnamese Store listings
  ```
- **Có gì mới ở V4.1 (`vi-VN`):**
  ```text
  • Bổ sung gói native ARM64 tối ưu hiệu năng và pin cho Surface Pro 11 / Copilot+ PC (Snapdragon)
  • Thêm nút "Mở bảng bài giảng mẫu" 1-click kèm hình học vector và công thức LaTeX offline
  • Thêm nút Đánh giá trên Microsoft Store (Cài đặt -> Trợ giúp & Giới thiệu) và lời mời đánh giá nhẹ nhàng sau khi sử dụng
  • Nâng cấp bộ ảnh giới thiệu Store Marketing Showcase riêng cho tiếng Anh và tiếng Việt
  ```

---

## PHẦN D — Bộ Icon & 5 Ảnh Screenshot + Phụ đề từng ảnh (Copy-paste)

*(Microsoft Partner Center giới hạn mỗi phụ đề dưới **200 ký tự** — toàn bộ câu dưới đây đều đã cân độ dài chuẩn, súc tích và nêu bật đúng giá trị khi người dùng xem trên Microsoft Store).*

### 1. Bảng phân biệt Icon Free vs Trả phí (`300 × 300 px`)

| Gói | Tệp ảnh | Đặc điểm nhận diện | Vị trí upload trên Partner Center |
|---|---|---|---|
| **FluentInk (Free)** | `packaging/StoreAssets/Icons/FluentInk_Free_300x300.png` | Logo ngòi bút chữ F nền xanh ngọc đậm, không badge, gọn sạch | **App Submission → Store listings → Store logos / Box art (`1:1`)** *(hoặc dùng kèm logo manifest)* |
| **FluentInk Premium (`fluentink-premium`)** | `packaging/StoreAssets/Icons/FluentInk_Premium_300x300.png` | Khung vàng kim + ngôi sao góc phải + nhãn **`PREMIUM`** ở đáy | **Add-on Submission → Store listings → Store icon (`300×300`)** |

*Ghi chú bên trong app V4.0:* Các mục tính năng trả phí như **Trình chiếu (F5)**, **Trợ giảng AI (BYOK)**, **Thước đo góc / Compa (P)** và **Giấy OLED** đã tự gắn huy hiệu **`PRO`** màu vàng (tự ẩn sau khi mua Premium).

### 2. Bộ 5 Ảnh Marketing Showcase (`1920 × 1080 px` · Bản riêng `en-US` & `vi-VN`)

*(Đã nâng cấp thành dạng Marketing Showcase có tiêu đề lớn, huy hiệu giá trị và 3 feature chip dễ đọc ngay cả khi thu nhỏ trên trang tìm kiếm Microsoft Store. Chỉ cần cập nhật **Store listings** trên Partner Center — **không cần build hay upload lại file MSIX**).*

- **Listing `English (United States)` & quốc tế:** upload 5 ảnh từ `packaging/StoreAssets/Screenshots/en-US/`
- **Listing `Vietnamese (Vietnam)`:** upload 5 ảnh từ `packaging/StoreAssets/Screenshots/vi-VN/`
- Thư mục gốc `packaging/StoreAssets/Screenshots/` cũng đã được đồng bộ theo bản `en-US` mới nhất.

| STT | Tệp ảnh | Tiêu đề trên ảnh (EN / VI) | Phụ đề Tiếng Anh (`en-US`) | Phụ đề Tiếng Việt (`vi-VN`) |
|---|---|---|---|---|
| **1** | `01_chalkboard_two_sidebars.png` | **Write Smoothly. Teach Offline.** / **Viết mượt mà. Dạy học không mỏi mắt.** | `Eye-friendly ChalkGreen grid canvas with 7 adaptive chalk colors, multi-tab notebooks, and two clean sidebars.` | `Bảng xanh rêu dịu mắt mặc định, 7 màu phấn thích ứng, đa tab phiên ghi chú và giao diện 2 sidebar gọn gàng.` |
| **2** | `02_pdf_annotation_search.png` | **Annotate Long PDFs & Search Ink** / **Chú thích PDF dài & Tìm chữ viết tay** | `Annotate long PDFs with low-latency ink & highlighters, manage page thumbnails, and search handwriting & PDF text.` | `Chú thích PDF dài mượt mà, quản lý trang thu nhỏ và tìm kiếm tức thì cả chữ viết tay lẫn nội dung PDF.` |
| **3** | `03_geometry_templates_ruler.png` | **34 STEM Shapes, Ruler & Protractor** / **34 Mẫu hình STEM, Thước & Compa ảo** | `Draw accurate diagrams using the Virtual Ruler, Protractor (PRO), Smart Shape Snap, and 34 built-in STEM templates.` | `Vẽ hình chuẩn xác với Thước thẳng, Compa/Thước đo góc (PRO), nắn hình thông minh và 34 mẫu Toán–Lý–Hóa.` |
| **4** | `04_ai_assistant_latex_export.png` | **AI Teaching Assistant & LaTeX Math** / **Trợ giảng AI (BYOK) & Công thức LaTeX** | `Dock the BYOK AI Teaching Assistant, render crisp offline LaTeX equations, and export up to 3x PNG or Print PDF.` | `Trợ giảng AI (BYOK) gắn gọn cạnh bảng, chèn công thức Toán LaTeX ngoại tuyến và xuất PNG 3x / PDF sắc nét.` |
| **5** | `05_presentation_audio_sync.png` | **Present Live (F5) & Audio Sync** / **Trình chiếu F5 & Ghi âm đồng bộ nét bút** | `Present fullscreen (F5) with Laser & Spotlight, record Audio Sync linked to strokes, and access tools via File Drawer.` | `Trình chiếu F5 với Tia Laser & Đèn Spotlight, ghi âm Audio Sync theo nét bút và mở nhanh từ ngăn kéo Tệp.` |
